using System.Net.Http;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Beta.Messages;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>What a tool call did, told back to Claude.</summary>
/// <param name="Spoken">What the user hears when no model puts it into words: null for the result itself, empty when VoiceDash already said it.</param>
public sealed record ToolOutcome(string Result, bool IsError = false, string? Spoken = null);

/// <summary>
/// Talks to Claude for anything that isn't a built-in command. Streams the reply so speech starts early,
/// and gives Claude the tools in <see cref="ToolRegistry"/> (closing an app still asks the user).
/// </summary>
/// <param name="http">For tests. The real connection when left out.</param>
public sealed class ClaudeAssistant(HttpClient? http = null) : IClaude
{
    private const string Model = "claude-opus-5-5";
    private const int MaxToolRounds = 4;

    private readonly List<BetaMessageParam> _history = [];
    private AnthropicClient? _client;

    public bool IsConfigured => _client is not null;

    public void Configure(string? apiKey) =>
        _client = string.IsNullOrWhiteSpace(apiKey) ? null : http is null ? new AnthropicClient { ApiKey = apiKey } : new AnthropicClient { ApiKey = apiKey, HttpClient = http, MaxRetries = 0 };

    public void Reset() => _history.Clear();

    /// <param name="oneOff">Keeps the question out of the conversation: it sees nothing said before, and nothing of it is
    /// remembered. For questions that carry a web page's text, which must not be around when actions are allowed again.</param>
    public async Task AskAsync(
        Permit permit,
        string question,
        IReadOnlyList<AppEntry> apps,
        Func<ActionTag, Task<ToolOutcome>> runTool,
        Action<string> onText,
        Action<string> onSentence,
        CancellationToken ct,
        Action<long>? onTokens = null,
        bool oneOff = false)
    {
        Policies.Check(permit, PolicyAction.AskClaude);
        if (_client is null) throw new InvalidOperationException("Claude isn't configured.");

        List<BetaMessageParam> history = oneOff ? [] : _history;
        history.Add(new BetaUserMessageParam { Content = Privacy.Clean(question) });
        var chunker = new SentenceChunker();

        try
        {
            for (int round = 0; round <= MaxToolRounds; round++)
            {
                if (round > 0) Policies.Check(permit.Again(), PolicyAction.AskClaude); // what its tools found goes to it
                var parameters = new MessageCreateParams
                {
                    Model = Model,
                    MaxTokens = 16000,
                    System = SystemPrompt(apps),
                    Messages = [.. history],
                    Tools = Tools(),
                    // Spoken replies are short; low effort keeps the wait before the voice starts short.
                    OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                    Betas = ["server-side-fallback-2026-07-01"],
                    Fallbacks = new Default(),
                };

                var aggregator = new BetaMessageContentAggregator();
                await foreach (var ev in _client.Beta.Messages.CreateStreaming(parameters, ct).CollectAsync(aggregator).WithCancellation(ct))
                {
                    if (ev.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
                    {
                        onText(text.Text);
                        foreach (var sentence in chunker.Push(text.Text)) onSentence(sentence);
                    }
                }
                if (chunker.Flush() is { } rest) onSentence(rest);

                BetaMessage message = aggregator.Message();
                if (message.Usage is { } usage)
                    onTokens?.Invoke(usage.InputTokens + usage.OutputTokens + (usage.CacheCreationInputTokens ?? 0) + (usage.CacheReadInputTokens ?? 0));
                history.Add(new BetaAssistantMessageParam
                {
                    Content = message.Content.Select(ForHistory).ToList(),
                });

                var stop = message.StopReason?.Raw();
                if (stop == "refusal")
                {
                    Say("I can't help with that one.", onText, onSentence);
                    return;
                }
                if (stop == "max_tokens")
                {
                    Say(" That's as much as I can say in one go.", onText, onSentence);
                    return;
                }
                if (stop != "tool_use") return;

                var results = new List<BetaContentBlockParam>();
                foreach (var block in message.Content)
                {
                    if (!block.TryPickToolUse(out BetaToolUseBlock? use)) continue;
                    ct.ThrowIfCancellationRequested();
                    var outcome = await RunToolAsync(use, runTool);
                    results.Add(new BetaToolResultBlockParam
                    {
                        ToolUseID = use.ID,
                        Content = Privacy.Clean(outcome.Result),
                        IsError = outcome.IsError,
                    });
                }
                // All results go back in one message, one per tool call.
                history.Add(new BetaUserMessageParam { Content = results });
            }
        }
        catch
        {
            // Keep the history valid for the next question: drop this exchange if it didn't finish cleanly.
            TrimToLastCompleteTurn(history);
            throw;
        }
    }

    public ISkillTalk Begin(Permit permit, Action<long> onTokens, bool longReply = false)
    {
        Policies.Check(permit, PolicyAction.AskClaude);
        var client = _client ?? throw new InvalidOperationException("Claude isn't configured.");
        var lines = new List<BetaMessageParam>();
        return new ClaudeSkillTalk(async (system, message, ct) =>
        {
            Policies.Check(permit.Again(), PolicyAction.AskClaude);
            lines.Add(new BetaUserMessageParam { Content = message });
            var parameters = new MessageCreateParams
            {
                Model = Model,
                MaxTokens = longReply ? 32000 : 8000,
                System = system,
                Messages = [.. lines],
                OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
            };
            var aggregator = new BetaMessageContentAggregator();
            var reply = new StringBuilder();
            await foreach (var ev in client.Beta.Messages.CreateStreaming(parameters, ct).CollectAsync(aggregator).WithCancellation(ct))
                if (ev.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text)) reply.Append(text.Text);
            var whole = aggregator.Message();
            if (whole.Usage is { } usage) onTokens(usage.InputTokens + usage.OutputTokens + (usage.CacheCreationInputTokens ?? 0) + (usage.CacheReadInputTokens ?? 0));
            lines.Add(new BetaAssistantMessageParam { Content = whole.Content.Select(ForHistory).ToList() });
            return reply.ToString();
        }, () => { });
    }

    private static async Task<ToolOutcome> RunToolAsync(BetaToolUseBlock use, Func<ActionTag, Task<ToolOutcome>> runTool)
    {
        // Validate before acting: inputs can arrive incomplete if the stream was cut off.
        var check = ToolRegistry.Check(use.Name, use.Input);
        if (!check.Ok) return new ToolOutcome("INVALID_INPUT: " + check.Error, IsError: true);
        try
        {
            return await runTool(check.Action!);
        }
        catch (Exception ex)
        {
            AppPaths.LogError($"Tool {use.Name}", ex);
            return new ToolOutcome($"Failed: {ex.Message}", IsError: true);
        }
    }

    private static void Say(string text, Action<string> onText, Action<string> onSentence)
    {
        onText(text);
        onSentence(text.Trim());
    }

    private static void TrimToLastCompleteTurn(List<BetaMessageParam> history)
    {
        // A complete turn ends with an assistant message that isn't waiting on tool results.
        while (history.Count > 0)
        {
            var last = history[^1];
            if (last.Role.Raw() == "assistant" && !WaitsOnTools(last)) return;
            history.RemoveAt(history.Count - 1);
        }
    }

    private static bool WaitsOnTools(BetaMessageParam message) =>
        JsonSerializer.Serialize(message).Contains("\"tool_use\"", StringComparison.Ordinal);

    private static string SystemPrompt(IReadOnlyList<AppEntry> apps)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are the voice assistant inside VoiceDash, an app launcher on the user's Windows PC.");
        sb.AppendLine("Your replies are read aloud by a text-to-speech voice and also shown as text.");
        sb.AppendLine("Answer in one to three short spoken sentences. Plain text only: no markdown, lists, headings or emoji.");
        sb.AppendLine("The user speaks to you, so their words may contain speech-recognition mistakes; go with the most likely meaning.");
        sb.AppendLine("You can act on the user's computer with your tools. " + ToolRegistry.Guidance);
        sb.AppendLine();
        sb.AppendLine("Apps on the dashboard:");
        foreach (var app in apps)
        {
            var aliases = app.Aliases is { Count: > 0 } ? $" (also called: {string.Join(", ", app.Aliases)})" : "";
            sb.AppendLine($"- {app.Name}{aliases}");
        }
        return Privacy.Clean(sb.ToString());
    }

    /// <summary>A block of Claude's reply as it goes back with the next question. By now it's whole, however it was cut up while streaming.</summary>
    private static BetaContentBlockParam ForHistory(BetaContentBlock block) =>
        block.TryPickText(out var text) && Privacy.Filter.Clean(text.Text) is { Found: true } clean
            ? new BetaTextBlockParam { Text = clean.Text }
            : new BetaContentBlockParam(block.Json);

    private static List<BetaToolUnion> Tools()
    {
        var tools = new List<BetaToolUnion>();
        foreach (var tool in ToolRegistry.All)
        {
            var schema = ToolRegistry.ArgumentSchema(tool);
            tools.Add(new BetaTool
            {
                Name = tool.Name,
                Description = tool.Description,
                EagerInputStreaming = true,
                InputSchema = new()
                {
                    Properties = schema["properties"]!.AsObject().ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value)),
                    Required = [.. schema["required"]!.AsArray().Select(r => r!.GetValue<string>())],
                },
            });
        }
        return tools;
    }
}
