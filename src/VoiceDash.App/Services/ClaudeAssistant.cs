using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Beta.Messages;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>What a tool call did, told back to Claude.</summary>
public sealed record ToolOutcome(string Result, bool IsError = false);

/// <summary>
/// Talks to Claude for anything that isn't a built-in command. Streams the reply so speech starts early,
/// and gives Claude two tools: open and close an app from the dashboard (closing still asks the user).
/// </summary>
public sealed class ClaudeAssistant
{
    private const string Model = "claude-opus-5-5";
    private const int MaxToolRounds = 4;

    private readonly List<BetaMessageParam> _history = [];
    private AnthropicClient? _client;

    public bool IsConfigured => _client is not null;

    public void Configure(string? apiKey) =>
        _client = string.IsNullOrWhiteSpace(apiKey) ? null : new AnthropicClient { ApiKey = apiKey };

    public void Reset() => _history.Clear();

    /// <param name="oneOff">Keeps the question out of the conversation: it sees nothing said before, and nothing of it is
    /// remembered. For questions that carry a web page's text, which must not be around when actions are allowed again.</param>
    public async Task AskAsync(
        string question,
        IReadOnlyList<AppEntry> apps,
        Func<string, string, ToolOutcome> runTool,
        Action<string> onText,
        Action<string> onSentence,
        CancellationToken ct,
        Action<long>? onTokens = null,
        bool oneOff = false)
    {
        if (_client is null) throw new InvalidOperationException("Claude isn't configured.");

        List<BetaMessageParam> history = oneOff ? [] : _history;
        history.Add(new BetaUserMessageParam { Content = question });
        var chunker = new SentenceChunker();

        try
        {
            for (int round = 0; round <= MaxToolRounds; round++)
            {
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
                    Content = message.Content.Select(b => new BetaContentBlockParam(b.Json)).ToList(),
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
                    var outcome = RunTool(use, runTool);
                    results.Add(new BetaToolResultBlockParam
                    {
                        ToolUseID = use.ID,
                        Content = outcome.Result,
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

    private static ToolOutcome RunTool(BetaToolUseBlock use, Func<string, string, ToolOutcome> runTool)
    {
        // Validate before acting: inputs can arrive incomplete if the stream was cut off.
        if (!use.Input.TryGetValue("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(nameEl.GetString()))
        {
            return new ToolOutcome("INVALID_INPUT: 'name' must be the app's name as a string.", IsError: true);
        }
        try
        {
            return runTool(use.Name, nameEl.GetString()!);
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
        sb.AppendLine("To search the web call web_search with the words; to open a website call open_website with its name or address. " +
                      "Both open a new tab in the browser the user has open.");
        sb.AppendLine("launch_app opens any app installed on the PC (the dashboard apps below, or anything in the Start menu by its usual name). " +
                      "close_app closes a dashboard app; the user confirms out loud afterwards, so don't ask first yourself. " +
                      "switch_tab and scroll work in the browser the user has open. When the user asks about the page they're on, its text comes with the question. " +
                      "You can't type into pages, click links or buttons, fill in forms, or open or change files; if asked, say so briefly.");
        sb.AppendLine();
        sb.AppendLine("Apps on the dashboard:");
        foreach (var app in apps)
        {
            var aliases = app.Aliases is { Count: > 0 } ? $" (also called: {string.Join(", ", app.Aliases)})" : "";
            sb.AppendLine($"- {app.Name}{aliases}");
        }
        return sb.ToString();
    }

    private static List<BetaToolUnion> Tools()
    {
        BetaTool Make(string name, string description, string nameMeans = "The app's name as it appears on the dashboard list.") => new()
        {
            Name = name,
            Description = description,
            EagerInputStreaming = true,
            InputSchema = new()
            {
                Properties = new Dictionary<string, JsonElement>
                {
                    ["name"] = JsonSerializer.SerializeToElement(new { type = "string", description = nameMeans }),
                },
                Required = ["name"],
            },
        };

        return
        [
            Make("launch_app", "Open an app: one from the dashboard or any app installed on the PC.", "The app's name, as on the dashboard or in the Start menu."),
            Make("close_app", "Close an app from the user's dashboard. The user is asked to confirm out loud before it closes."),
            Make("web_search", "Search the web with DuckDuckGo in a new browser tab.", "The words to search for."),
            Make("open_website", "Open a website in a new browser tab.", "The site's name or address, like youtube or bbc.co.uk."),
            Make("switch_tab", "Switch tabs in the browser the user has open.", "next, previous, last, a tab number like 3, or words from the tab's title."),
            Make("scroll", "Scroll the page in the browser the user has open.", "down, up, top or bottom."),
        ];
    }
}
