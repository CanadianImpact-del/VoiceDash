using System.Net.Http;
using Anthropic.Exceptions;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>The owner's conversation with Claude: a question goes out, and the answer is shown and said while it comes.</summary>
/// <param name="act">Carries out what Claude wants done: what, whether the question came without the wake word, its words, and when Stop was pressed.</param>
internal sealed class ClaudeTalk(Models models, UnheardByClaude unheard, NotesForModels notesForModels, KeptAnswers kept, LastRequest lastRequest, WhoAsks who, Thinking thinking,
    StopSwitch stop, Speaking speaking, TimeProvider clock, Func<ActionTag, bool, string, CancellationToken, Task<ToolOutcome>> act)
{
    private static readonly ToolOutcome ActionsOff = new("Actions are turned off while answering about a web page. Just answer the question.");

    private DateTimeOffset? _askedBack; // when Claude ended its answer with a question

    /// <summary>An answer is complete, or isn't coming.</summary>
    public event Action? Ended;

    /// <summary>"Would you like me to suggest wording?" was only just said, so a yes is for Claude.</summary>
    public bool AskedBack => _askedBack is { } at && clock.GetLocalNow() - at < TimeSpan.FromMinutes(2);

    public void StartOver()
    {
        Forget();
        kept.NewConversation();
        speaking.Reply("Started a new conversation.");
    }

    /// <summary>Nothing that was said until now goes along with the next question.</summary>
    public void Forget()
    {
        thinking.Cancel();
        models.EndConversation();
        unheard.Forget();
        _askedBack = null;
    }

    /// <param name="allowActions">False while Claude reads a web page, so text written in a page can't make it act.
    /// Such a question is also kept out of the conversation, or the page would still be there for the next one.</param>
    /// <param name="said">The user's own words, when the question sent is reworded.</param>
    /// <returns>How it went, for the routing log.</returns>
    public async Task<string> AskAsync(string question, bool allowActions = true, string? said = null)
    {
        if (Privacy.Filter.Clean(said ?? question).Found)
        {
            speaking.Reply(Privacy.SecretInQuestion);
            return "held back";
        }
        var before = unheard.TakeBefore();
        bool inConversation = allowActions && said is null; // a question about a page, or a reworded one, stands by itself
        _askedBack = null;
        var (followUp, pressed) = (who.FollowUp, stop.Token);
        var ruling = Ruling.On(new(PolicyAction.AskClaude, who.Owner));
        if (ruling.Given is not { } permit)
        {
            speaking.Reply(ruling.Result.Reason);
            return "turned off";
        }
        if (!models.ClaudeConfigured)
        {
            speaking.Reply("I can open and close apps, tell you the time, date and weather, and search the web. " +
                  (models.ViaClaudeCode
                      ? "To answer anything else, install Claude Code, or add a Claude API key in Settings."
                      : "To answer anything else, add a Claude API key in Settings."));
            return "not set up";
        }

        var job = thinking.Begin();
        var entry = new LogEntry(Who.Claude, "", speaking.OutLoud) { IsPending = true };
        speaking.Show(entry);
        thinking.Show(local: false);

        try
        {
            var notes = inConversation ? await notesForModels.ForClaudeAsync(question) : [];
            job.Token.ThrowIfCancellationRequested();
            if (notes.Count > 0) notesForModels.ShowUsed(notes, "Sent to Claude with your question");
            before = inConversation ? unheard.AfterReuse() + before : "";
            bool acted = false;
            lastRequest.Sent("your question", LastRequest.Claude);
            if (!allowActions) lastRequest.Sent("the page", LastRequest.Claude);
            if (before.Length > 0) lastRequest.Sent("what came before it", LastRequest.Claude);
            if (notes.Count > 0) lastRequest.Sent("some of your notes", LastRequest.Claude);
            await models.AskClaudeAsync(permit, before + question + (notes.Count > 0 ? Memory.Excerpts(notes) : ""),
                async action =>
                {
                    job.Token.ThrowIfCancellationRequested(); // here, where Stop is pressed too, so it can't come in between
                    acted = true;
                    return allowActions ? await act(action, followUp, said ?? question, pressed) : ActionsOff;
                },
                text => entry.Text += text,
                sentence => { if (!job.IsCancellationRequested) speaking.Say(sentence); },
                oneOff: !allowActions, job.Token);
            // Only in the conversation: an answer about a page isn't remembered there.
            if (allowActions && entry.Text.TrimEnd().EndsWith('?')) _askedBack = clock.GetLocalNow();
            // Never a question about a page, or an answer that has something from memory in it.
            if (inConversation && notes.Count == 0) await kept.KeepAsync(question, entry.Text, "Claude", lasting: !acted);
            return "answered";
        }
        catch (Exception ex) when (job.IsCancellationRequested && ex is OperationCanceledException or InputRefusedException or ClaudeCodeException)
        {
            entry.Text += entry.Text.Length > 0 ? " (stopped)" : "(stopped)";
            return "cancelled";
        }
        catch (Exception ex) when (ex is ClaudeCodeException or InputRefusedException) { Failed(entry, ex.Message); }
        catch (AnthropicUnauthorizedException) { Failed(entry, "Claude didn't accept the API key. Check it in Settings."); }
        catch (AnthropicRateLimitException) { Failed(entry, "Claude is busy right now. Try again in a minute."); }
        catch (AnthropicBadRequestException ex) when (ex.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase))
        {
            Failed(entry, "Your Claude Console account is out of API credits. Add some under Billing in the Console.");
        }
        catch (AnthropicServiceException ex) { AppPaths.LogError("Claude", ex); Failed(entry, "Claude had a problem with that request. The details are in errors.log."); }
        catch (Exception ex) when (ex is AnthropicIOException or HttpRequestException or TaskCanceledException)
        {
            AppPaths.LogError("Reaching Claude", ex);
            Failed(entry, "I can't reach Claude. Check your internet connection.");
        }
        catch (Exception ex) { AppPaths.LogError("Asking Claude", ex); Failed(entry, "Something went wrong with that question. The details are in errors.log."); }
        finally
        {
            entry.IsPending = false;
            thinking.End(job);
            Ended?.Invoke();
        }
        return "failed";
    }

    private void Failed(LogEntry entry, string message)
    {
        if (entry.Text.Length == 0) speaking.TakeBack(entry);
        speaking.Reply(message);
    }
}
