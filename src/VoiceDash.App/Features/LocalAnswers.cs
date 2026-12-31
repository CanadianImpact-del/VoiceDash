using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>The model on this PC. It answers from the owner's notes or with what it knows and can look up, or it uses a tool. What's too hard for it, or meant for Claude, goes on.</summary>
/// <param name="act">Carries out what it wants done: what, the owner's words, and when Stop was pressed.</param>
internal sealed class LocalAnswers(Models models, NotesForModels notes, KeptAnswers kept, UnheardByClaude unheard, LastRequest lastRequest, Thinking thinking, Speaking speaking,
    Func<ActionTag, string, CancellationToken, Task<ToolOutcome>> act) : IAnswers
{
    public async Task<bool> AnswerAsync(OwnersQuestion question)
    {
        if (await DecideAsync(question) is not { } decision) return true;

        if (decision is { Kind: RouteKind.Answer, LookedUp: false, Text: { } said } && unheard.Repeats(said) && models.ClaudeReady)
        {
            unheard.Answered(question.Words, said);
            decision = RouteDecision.ToClaude(ClaudeReason.SaidBefore);
        }

        switch (decision.Kind)
        {
            case RouteKind.Tool:
                await UseAsync(decision, question);
                return true;
            case RouteKind.Answer:
                speaking.Reply(decision.Text!);
                if (decision.LookedUp) speaking.Show("From the copy of Wikipedia on this PC.");
                unheard.Answered(question.Words, decision.Text!);
                Ended(question, decision.LookedUp ? "looked up" : "answered");
                await kept.KeepAsync(question.Words, decision.Text!, "the local model", lasting: true);
                return true;
            case RouteKind.Claude when decision.Reason == ClaudeReason.NotReady && !models.ClaudeReady && models.LocalLoading:
                speaking.Reply("The local model is still loading. Try again in a moment.");
                Ended(question, "still loading");
                return true;
            default:
                question.Reason = decision.Reason;
                return false;
        }
    }

    /// <summary>What the model makes of it. Null when that was the answer already, or Stop was pressed.</summary>
    private async Task<RouteDecision?> DecideAsync(OwnersQuestion question)
    {
        var job = models.LocalOn && !question.ForClaude ? thinking.Begin() : null;
        try
        {
            if (job is not null && await notes.AnswerAsync(question.Words, job.Token) is { } known)
            {
                speaking.Reply(known);
                Ended(question, "from memory");
                return null;
            }
            var deciding = models.DecideAsync(question.Words, question.ForClaude, job?.Token ?? CancellationToken.None);
            if (!deciding.IsCompleted) thinking.Show(local: true);
            return await deciding;
        }
        catch (OperationCanceledException) { Ended(question, "cancelled"); return null; }
        finally
        {
            if (job is not null && thinking.End(job)) { thinking.Local = false; thinking.Hide(); }
        }
    }

    private async Task UseAsync(RouteDecision decision, OwnersQuestion question)
    {
        var action = decision.Action!;
        unheard.Over();
        lastRequest.Asked = question.Words;
        ToolOutcome outcome;
        try { outcome = await act(action, question.Words, question.Stop); }
        catch (Exception ex)
        {
            AppPaths.LogError($"Tool {action.Action}", ex);
            outcome = new ToolOutcome("That didn't work.", IsError: true);
        }
        if ((outcome.Spoken ?? outcome.Result) is { Length: > 0 } say) speaking.Reply(say, question.Stop);
        Ended(question, $"{action.Action}{(outcome.IsError ? " failed" : decision.NeedsConfirmation ? " (asks first)" : "")}");
    }

    private void Ended(OwnersQuestion question, string outcome) => lastRequest.Route("local", question.Clock.Elapsed, outcome, question.Phrase);
}

/// <summary>The last in the chain: Claude answers, or says what's missing for that.</summary>
internal sealed class ClaudeAnswers(UnheardByClaude unheard, LastRequest lastRequest) : IAnswers
{
    public async Task<bool> AnswerAsync(OwnersQuestion question)
    {
        bool told = unheard.Tell(question.Words, question.Reason);
        var went = await question.AskClaude();
        unheard.TakeBefore(); // it was for this question only, whatever became of that
        if (told && went == "answered") went = LastRequest.InContext;
        lastRequest.Route("Claude", question.Clock.Elapsed, $"{went} ({question.Reason})", question.Phrase);
        return true;
    }
}
