using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VoiceDash.Core;

/// <summary>A small language model running on this PC.</summary>
public interface ILocalModel
{
    /// <summary>Turned on in Settings. When false nothing else here is ever called.</summary>
    bool Enabled { get; }

    /// <summary>Loaded and able to answer right now.</summary>
    bool Ready { get; }

    /// <summary>Starts loading in the background, if it isn't already. Returns at once and never throws.</summary>
    void BeginLoading();

    /// <summary>The model's reply, constrained to the JSON schema. Throws when the server fails.</summary>
    Task<string> CompleteAsync(string system, string phrase, JsonObject schema, CancellationToken ct);
}

public enum RouteKind { Tool, Answer, Claude }

/// <summary>Why a phrase went to Claude.</summary>
public enum ClaudeReason
{
    None,
    /// <summary>The local model is turned off.</summary>
    LocalOff,
    /// <summary>"Hey Claude, ..."</summary>
    Addressed,
    /// <summary>About the web page on screen.</summary>
    AboutPage,
    TooLong,
    /// <summary>Not loaded: it starts loading for next time, unless it just failed.</summary>
    NotReady,
    TimedOut,
    ServerError,
    BadReply,
    UnknownTool,
    BadArguments,
    /// <summary>The model said Claude should take it.</summary>
    Escalated,
}

/// <summary>What to do with a phrase the parser didn't know.</summary>
/// <param name="NeedsConfirmation">The action may only run after the user says yes.</param>
public sealed record RouteDecision(RouteKind Kind, ActionTag? Action = null, string? Text = null, bool NeedsConfirmation = false, ClaudeReason Reason = ClaudeReason.None)
{
    public static RouteDecision ToClaude(ClaudeReason reason) => new(RouteKind.Claude, Reason: reason);
}

/// <summary>
/// Decides between the local model and Claude for phrases the parser doesn't know. The model may run one tool, answer
/// simple chat, or pass; anything unexpected at all goes to Claude, so the local model can only ever save time.
/// </summary>
public sealed class LocalRouter(ILocalModel model, TimeSpan? timeout = null)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(6);
    public const int MaxPhraseLength = 400;
    public const int MaxAnswerLength = 600;

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    /// <param name="phrase">The words, without the wake word.</param>
    /// <param name="addressedToClaude">The user said "hey Claude".</param>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> is cancelled.</exception>
    public async Task<RouteDecision> DecideAsync(string phrase, bool addressedToClaude, IReadOnlyList<AppEntry> apps, CancellationToken ct = default)
    {
        if (!model.Enabled) return RouteDecision.ToClaude(ClaudeReason.LocalOff);
        if (addressedToClaude) return RouteDecision.ToClaude(ClaudeReason.Addressed);
        if (CommandParser.IsAboutPage(phrase)) return RouteDecision.ToClaude(ClaudeReason.AboutPage);
        if (phrase.Length > MaxPhraseLength) return RouteDecision.ToClaude(ClaudeReason.TooLong);
        if (!model.Ready)
        {
            model.BeginLoading(); // nobody waits for it: Claude takes this one
            return RouteDecision.ToClaude(ClaudeReason.NotReady);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        string reply;
        try
        {
            // WaitAsync, so a model that ignores the token can't hold the user up either.
            reply = await model.CompleteAsync(SystemPrompt(apps), phrase, ReplySchema(), limit.Token).WaitAsync(limit.Token);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception) when (limit.IsCancellationRequested) { return RouteDecision.ToClaude(ClaudeReason.TimedOut); }
        catch (Exception) { return RouteDecision.ToClaude(ClaudeReason.ServerError); }
        ct.ThrowIfCancellationRequested();
        return Read(reply);
    }

    /// <summary>Checks the reply again in full: the schema only shapes what the model writes, and an old server may ignore it.</summary>
    public static RouteDecision Read(string? reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply ?? "");
            var root = doc.RootElement;
            // Anything but one object, such as a list of calls, isn't accepted: at most one action per phrase.
            if (root.ValueKind != JsonValueKind.Object) return RouteDecision.ToClaude(ClaudeReason.BadReply);
            switch (Text(root, "kind"))
            {
                case "escalate": return RouteDecision.ToClaude(ClaudeReason.Escalated);

                case "answer":
                    var text = SpeechText.Clean(Text(root, "text"));
                    return text.Length is 0 or > MaxAnswerLength
                        ? RouteDecision.ToClaude(ClaudeReason.BadReply)
                        : new RouteDecision(RouteKind.Answer, Text: text);

                case "tool":
                    if (ToolRegistry.Find(Text(root, "name")) is not { } tool) return RouteDecision.ToClaude(ClaudeReason.UnknownTool);
                    if (!root.TryGetProperty("args", out var args) || args.ValueKind != JsonValueKind.Object)
                        return RouteDecision.ToClaude(ClaudeReason.BadArguments);
                    var check = ToolRegistry.Check(tool.Name, args.EnumerateObject().Select(p => KeyValuePair.Create(p.Name, p.Value)));
                    return check.Ok
                        ? new RouteDecision(RouteKind.Tool, check.Action, NeedsConfirmation: ConfirmationGate.RequiresConfirmation(tool))
                        : RouteDecision.ToClaude(ClaudeReason.BadArguments);

                default: return RouteDecision.ToClaude(ClaudeReason.BadReply);
            }
        }
        catch (JsonException) { return RouteDecision.ToClaude(ClaudeReason.BadReply); }
        catch (InvalidOperationException) { return RouteDecision.ToClaude(ClaudeReason.BadReply); } // broken surrogate pairs in a string

        static string? Text(JsonElement o, string name) =>
            o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>One of: a tool with its own arguments, an answer, or escalate.</summary>
    public static JsonObject ReplySchema()
    {
        static JsonObject Const(string value) => new() { ["type"] = "string", ["enum"] = new JsonArray(value) };
        static JsonObject Shape(params (string Name, JsonNode Schema)[] parts)
        {
            // llama.cpp makes the model write the properties in this order.
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var (name, schema) in parts) { properties[name] = schema; required.Add(name); }
            return new() { ["type"] = "object", ["properties"] = properties, ["required"] = required, ["additionalProperties"] = false };
        }

        var choices = new JsonArray();
        foreach (var tool in ToolRegistry.All)
            choices.Add(Shape(("kind", Const("tool")), ("name", Const(tool.Name)), ("args", ToolRegistry.ArgumentSchema(tool))));
        choices.Add(Shape(("kind", Const("answer")), ("text", new JsonObject { ["type"] = "string" })));
        choices.Add(Shape(("kind", Const("escalate"))));
        return new JsonObject { ["oneOf"] = choices };
    }

    private static readonly (string Said, string Reply)[] Examples =
    [
        ("I need the calculator", """{"kind":"tool","name":"launch_app","args":{"target":"calculator"}}"""),
        ("we're finished with the calculator", """{"kind":"tool","name":"close_app","args":{"target":"calculator"}}"""),
        ("I'd like to check the bbc", """{"kind":"tool","name":"open_website","args":{"target":"bbc"}}"""),
        ("back to the beginning of the page", """{"kind":"tool","name":"scroll","args":{"target":"top"}}"""),
        ("hide this window", """{"kind":"tool","name":"minimize","args":{}}"""),
        ("another song", """{"kind":"tool","name":"spotify","args":{"target":"next"}}"""),
        ("does the store have a chess game", """{"kind":"tool","name":"store_search","args":{"target":"chess"}}"""),
        ("open word and then make a new tab", """{"kind":"escalate"}"""), // two actions
        ("how old is the moon", """{"kind":"escalate"}"""),
        ("hi there", """{"kind":"answer","text":"Hi! What can I do for you?"}"""),
    ];

    /// <summary>The examples are real replies; tests check that they're valid.</summary>
    public static IEnumerable<string> ExampleReplies => Examples.Select(e => e.Reply);

    public static string SystemPrompt(IReadOnlyList<AppEntry> apps)
    {
        var sb = new StringBuilder();
        sb.Append("You route phrases spoken to VoiceDash, a voice assistant on a Windows PC. Speech recognition may have misheard a word. ");
        sb.Append("Reply with exactly one JSON object, one of:\n");
        sb.Append("{\"kind\":\"tool\",\"name\":...,\"args\":{...}} when the user clearly asks for one of the actions below.\n");
        sb.Append("{\"kind\":\"answer\",\"text\":...} only for simple chat (hello, thank you, a joke) and for rewording text the user gives you. One or two short spoken sentences.\n");
        sb.Append("{\"kind\":\"escalate\"} for everything else. A stronger assistant takes over.\n");
        sb.Append("Always escalate: facts you may not know, news and current events, anything about today, maths, coding, advice, ");
        sb.Append("requests for more than one action, phrases that refer to something said earlier, and whenever you are unsure.\n");
        sb.Append("The actions are yours to use: never answer that you can't do one of them, or offer to do it. Use the tool, or escalate.\n\nActions:\n");
        foreach (var tool in ToolRegistry.All)
        {
            var args = new List<string>();
            if (tool.Target is { } target) args.Add($"target{(target.Required ? "" : " (optional)")}: {target.Description}");
            if (tool.TakesBrowser) args.Add("browser (optional): only if the user names one.");
            sb.Append($"- {tool.Name}: {tool.Description}{(args.Count > 0 ? " Args: " + string.Join(" ", args) : "")}\n");
        }
        sb.Append("\nExamples:\n");
        foreach (var (said, reply) in Examples) sb.Append(said).Append(" -> ").Append(reply).Append('\n');
        // The context is small, and an app list can be long.
        var names = string.Join(", ", apps.Select(a => a.Name));
        sb.Append("\nApps on the dashboard: ").Append(names.Length > 1500 ? names[..1500] : names).Append('.');
        return sb.ToString();
    }
}

/// <summary>A line of the routing log: when, who handled it, how long it took and how it went.</summary>
public static class RoutingLog
{
    /// <param name="words">The words said, only when the user asked for them to be kept.</param>
    public static string Line(DateTime when, string route, TimeSpan took, string outcome, string? words = null) =>
        string.Join('\t', new[] { when.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), route, $"{(long)took.TotalMilliseconds} ms", outcome, words }
            .OfType<string>().Select(OneLine));

    private static string OneLine(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
