using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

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

/// <summary>A question for the local model, with the shape its reply must have.</summary>
public sealed record LocalRequest(string System, string Phrase, JsonObject Schema);

public enum RouteKind
{
    Tool,
    Answer,
    Claude,
    /// <summary>Text is the article to look in. The router follows it up itself and never returns it.</summary>
    LookUp,
}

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
    /// <summary>Looked it up, but the answer wasn't there.</summary>
    NotFound,
    /// <summary>Looking it up failed or took too long.</summary>
    LookUpFailed,
    /// <summary>A joke, a story: the local model has one of each, and tells it every time.</summary>
    WantsVariety,
    /// <summary>"You already told me that": the local model hears one sentence at a time.</summary>
    LooksBack,
    /// <summary>The local model came up with the very answer it gave before.</summary>
    SaidBefore,
}

/// <summary>What to do with a phrase the parser didn't know.</summary>
/// <param name="NeedsConfirmation">The action may only run after the user says yes.</param>
/// <param name="LookedUp">The answer comes from the encyclopedia on this PC.</param>
public sealed record RouteDecision(RouteKind Kind, ActionTag? Action = null, string? Text = null, bool NeedsConfirmation = false,
    ClaudeReason Reason = ClaudeReason.None, bool LookedUp = false)
{
    public static RouteDecision ToClaude(ClaudeReason reason) => new(RouteKind.Claude, Reason: reason);
}

/// <summary>
/// Decides between the local model and Claude for phrases the parser doesn't know. The model may run one tool, answer
/// simple chat, look a fact up in the encyclopedia on this PC, or pass; anything unexpected at all goes to Claude, so the local model can only ever save time.
/// </summary>
public sealed partial class LocalRouter(ILocalModel model, TimeSpan? timeout = null, ILookUpSource? source = null)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(6);
    public const int MaxPhraseLength = 400;
    public const int MaxAnswerLength = 600;

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    /// <param name="phrase">The words, without the wake word.</param>
    /// <param name="addressedToClaude">The user said "hey Claude".</param>
    /// <param name="claudeReady">Without Claude, the local model's one joke is better than none.</param>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> is cancelled.</exception>
    public async Task<RouteDecision> DecideAsync(string phrase, bool addressedToClaude, IReadOnlyList<AppEntry> apps, CancellationToken ct = default, bool claudeReady = true)
    {
        if (!model.Enabled) return RouteDecision.ToClaude(ClaudeReason.LocalOff);
        if (addressedToClaude) return RouteDecision.ToClaude(ClaudeReason.Addressed);
        if (CommandParser.IsAboutPage(phrase)) return RouteDecision.ToClaude(ClaudeReason.AboutPage);
        if (phrase.Length > MaxPhraseLength) return RouteDecision.ToClaude(ClaudeReason.TooLong);
        if (claudeReady && LooksBack(phrase)) return RouteDecision.ToClaude(ClaudeReason.LooksBack);
        if (claudeReady && Variety().IsMatch(phrase)) return RouteDecision.ToClaude(ClaudeReason.WantsVariety);
        if (!model.Ready)
        {
            model.BeginLoading(); // nobody waits for it: Claude takes this one
            return RouteDecision.ToClaude(ClaudeReason.NotReady);
        }

        bool canLookUp = source is { Enabled: true };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        string reply;
        try
        {
            // WaitAsync, so a model that ignores the token can't hold the user up either.
            reply = await model.CompleteAsync(SystemPrompt(apps, canLookUp), phrase, ReplySchema(canLookUp), limit.Token).WaitAsync(limit.Token);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception) when (limit.IsCancellationRequested) { return RouteDecision.ToClaude(ClaudeReason.TimedOut); }
        catch (Exception) { return RouteDecision.ToClaude(ClaudeReason.ServerError); }
        ct.ThrowIfCancellationRequested();
        var decision = Read(reply, canLookUp);
        return decision.Kind == RouteKind.LookUp ? await LookUpAsync(decision.Text!, phrase, ct) : decision;
    }

    /// <summary>Is it about what was just said: a complaint, or asking for a different one?</summary>
    public static bool LooksBack(string phrase) => Back().IsMatch(phrase.Replace('\u2019', '\''));

    [GeneratedRegex(@"\b(?:jokes?|riddles?|limericks?|poems?|fun facts?|knock,? knock|make me (?:laugh|smile)|something funny|cheer me up|surprise me|entertain me|(?:tell|read|make up|write) (?:me |us )?(?:a|another) (?:\w+ )?story)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Variety();

    [GeneratedRegex(@"\b(?:already (?:told|said|heard|gave|given|answered|know)|(?:just|have) (?:told me|said) (?:that|this|it)|you (?:told me|said) (?:that|this|it|the same)|heard (?:that|this|it)(?: \w+)? (?:already|before)" +
        @"|(?:the )?same (?:\w+ )?(?:joke|answer|reply|response|thing|one|story)(?: again)?|(?:keep|keeps|stop) (?:repeating|saying|telling|giving)|repeat(?:ing)? yourself" +
        @"|(?:that's|that is|that was|you're|you are|you were) (?:wrong|incorrect|mistaken|not (?:right|true|correct|what))|(?:another|a different|a new|a better) (?:one|answer|joke)|what (?:do|did) you mean|why did you say)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Back();

    /// <summary>An answer from what the owner asked to be remembered, or null when it isn't in there or the model can't say.</summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> is cancelled.</exception>
    public async Task<string?> AnswerFromNotesAsync(string question, IReadOnlyList<MemoryNote> notes, CancellationToken ct)
    {
        if (!model.Enabled || !model.Ready || notes.Count == 0 || question.Length > MaxPhraseLength) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        try
        {
            var passages = notes.Select(n => new Passage($"The owner said on {n.At:yyyy-MM-dd}", n.Text));
            var reply = await model.CompleteAsync(LookUp.AnswerPrompt + " In the notes \"I\" and \"my\" mean the person who asks, so say \"you\" and \"your\".",
                LookUp.Question(question, passages), LookUp.AnswerSchema(), limit.Token).WaitAsync(limit.Token);
            ct.ThrowIfCancellationRequested();
            return LookUp.ReadAnswer(reply);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception) { return null; }
    }

    /// <summary>Finds passages about the topic and has the model answer from them, or say they don't have the answer.</summary>
    private async Task<RouteDecision> LookUpAsync(string topic, string question, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        try
        {
            var passages = await source!.FindAsync(topic, question, limit.Token).WaitAsync(limit.Token);
            if (passages.Count == 0) return RouteDecision.ToClaude(ClaudeReason.NotFound);
            var reply = await model.CompleteAsync(LookUp.AnswerPrompt, LookUp.Question(question, passages), LookUp.AnswerSchema(), limit.Token).WaitAsync(limit.Token);
            ct.ThrowIfCancellationRequested();
            return LookUp.ReadAnswer(reply) is { } answer
                ? new RouteDecision(RouteKind.Answer, Text: answer, LookedUp: true)
                : RouteDecision.ToClaude(ClaudeReason.NotFound);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (Exception) { return RouteDecision.ToClaude(ClaudeReason.LookUpFailed); }
    }

    /// <summary>
    /// Questions to put to the model while it loads, one of each kind and size, so the first real ones aren't slow: the
    /// graphics driver prepares itself for each, and the server remembers the instructions.
    /// </summary>
    public IReadOnlyList<LocalRequest> WarmUp(IReadOnlyList<AppEntry> apps)
    {
        bool canLookUp = source is { Enabled: true };
        var route = new LocalRequest(SystemPrompt(apps, canLookUp), "hello", ReplySchema(canLookUp));
        if (!canLookUp) return [route];
        var filler = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", LookUp.MaxPassageLength / 45));
        var passages = Enumerable.Range(1, LookUp.MaxPassages).Select(i => new Passage($"Fox {i}", filler));
        return [new LocalRequest(LookUp.AnswerPrompt, LookUp.Question("what does the fox jump over", passages), LookUp.AnswerSchema()), route];
    }

    /// <summary>Checks the reply again in full: the schema only shapes what the model writes, and an old server may ignore it.</summary>
    public static RouteDecision Read(string? reply, bool canLookUp = false)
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

                case "look_up" when canLookUp:
                    var topic = Text(root, "topic")?.Trim() ?? "";
                    return topic.Length is 0 or > ToolRegistry.MaxTargetLength || topic.Any(char.IsControl)
                        ? RouteDecision.ToClaude(ClaudeReason.BadArguments)
                        : new RouteDecision(RouteKind.LookUp, Text: topic);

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

    internal static JsonObject Const(string value) => new() { ["type"] = "string", ["enum"] = new JsonArray(value) };

    internal static JsonObject Shape(params (string Name, JsonNode Schema)[] parts)
    {
        // llama.cpp makes the model write the properties in this order.
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, schema) in parts) { properties[name] = schema; required.Add(name); }
        return new() { ["type"] = "object", ["properties"] = properties, ["required"] = required, ["additionalProperties"] = false };
    }

    /// <summary>One of: a tool with its own arguments, an answer, something to look up, or escalate.</summary>
    public static JsonObject ReplySchema(bool canLookUp = false)
    {
        var choices = new JsonArray();
        foreach (var tool in ToolRegistry.All)
            choices.Add(Shape(("kind", Const("tool")), ("name", Const(tool.Name)), ("args", ToolRegistry.ArgumentSchema(tool))));
        choices.Add(Shape(("kind", Const("answer")), ("text", new JsonObject { ["type"] = "string" })));
        if (canLookUp) choices.Add(Shape(("kind", Const("look_up")), ("topic", new JsonObject { ["type"] = "string" })));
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
        ("not this song again", """{"kind":"tool","name":"spotify","args":{"target":"next"}}"""),
        ("does the store have a chess game", """{"kind":"tool","name":"store_search","args":{"target":"chess"}}"""),
        ("open word and then make a new tab", """{"kind":"escalate"}"""), // two actions
        ("what will the news say tomorrow", """{"kind":"escalate"}"""),
        ("hi there", """{"kind":"answer","text":"Hi! What can I do for you?"}"""),
    ];

    private static readonly (string Said, string Reply)[] FactExamples = [("how old is the moon", """{"kind":"escalate"}""")];
    private static readonly (string Said, string Reply)[] LookUpExamples =
    [
        ("how old is the moon", """{"kind":"look_up","topic":"Moon"}"""),
        ("which country won the 1966 world cup", """{"kind":"look_up","topic":"1966 FIFA World Cup"}"""),
        ("who runs france these days", """{"kind":"escalate"}"""),
        ("which laptop is best", """{"kind":"escalate"}"""),
    ];

    /// <summary>The examples are real replies; tests check that they're valid.</summary>
    public static IEnumerable<string> ExampleReplies => Examples.Concat(FactExamples).Concat(LookUpExamples).Select(e => e.Reply);

    public static string SystemPrompt(IReadOnlyList<AppEntry> apps, bool canLookUp = false)
    {
        var sb = new StringBuilder();
        sb.Append("You route phrases spoken to VoiceDash, a voice assistant on a Windows PC. Speech recognition may have misheard a word. ");
        sb.Append("Reply with exactly one JSON object, one of:\n");
        sb.Append("{\"kind\":\"tool\",\"name\":...,\"args\":{...}} when the user clearly asks for one of the actions below.\n");
        sb.Append("{\"kind\":\"answer\",\"text\":...} only for simple chat (hello, thank you) and for rewording text the user gives you. One or two short spoken sentences.\n");
        if (canLookUp)
        {
            sb.Append("{\"kind\":\"look_up\",\"topic\":...} for a question about a lasting fact that an encyclopedia has: people, places, history, science, books, films. ");
            sb.Append("topic is the title of the Wikipedia article most likely to state the answer.\n");
        }
        sb.Append("{\"kind\":\"escalate\"} for everything else. A stronger assistant takes over.\n");
        sb.Append(canLookUp ? "Always escalate: who holds a job or a record now, prices, how to do something, comparisons, " : "Always escalate: facts you may not know, ");
        sb.Append("news and current events, anything about today, maths, coding, advice, ");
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
        foreach (var (said, reply) in Examples.Concat(canLookUp ? LookUpExamples : FactExamples)) sb.Append(said).Append(" -> ").Append(reply).Append('\n');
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

    /// <summary>Reads a line back, leaving out any words it holds. Null when it isn't one.</summary>
    public static (DateTimeOffset When, string Route, TimeSpan Took, string Outcome)? Parse(string line)
    {
        var parts = line.Split('\t');
        return parts.Length >= 4 && parts[2].EndsWith(" ms", StringComparison.Ordinal) && long.TryParse(parts[2][..^3], out var ms)
            && DateTime.TryParseExact(parts[0], "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var when)
            ? (new DateTimeOffset(when), parts[1], TimeSpan.FromMilliseconds(ms), parts[3])
            : null;
    }

    private static string OneLine(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
