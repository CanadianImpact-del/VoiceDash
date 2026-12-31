using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>A skill that's under way.</summary>
/// <param name="planned">It runs by itself, and nobody is there.</param>
/// <param name="phrase">What started it, by its number in the history. Null when it runs by itself.</param>
internal sealed class SkillRun(Skill skill, bool planned, long? phrase, CancellationTokenSource stop)
{
    public Skill Skill => skill;
    public bool Planned => planned;
    public long? Phrase => phrase;
    public CancellationTokenSource Stop => stop;
    /// <summary>It has read text that others wrote.</summary>
    public bool Untrusted { get; set; }
    public List<string> Used { get; } = [];
    /// <summary>Everything it called, also what didn't work: that may have gone out all the same.</summary>
    public List<string> Asked { get; } = [];
    /// <summary>The one it runs with now.</summary>
    public string? Model { get; set; }
    public bool WentToClaude { get; set; }
    /// <summary>What the owner answered in this run, word for word.</summary>
    public List<(string Question, string Answer)> Answers { get; } = [];
}

/// <summary>What a skill may do while it runs. Every tool goes through here: the policy decides, with what the run has read so far.</summary>
/// <param name="battery">How the battery is, in words.</param>
/// <param name="act">Does what any model may ask for, once the rules have allowed it.</param>
internal sealed class SkillTools(Facts facts, NotesForModels notes, Func<string> battery, SkillMaker maker, History history, Thinking thinking, Questions questions, Speaking speaking,
    Func<ActionTag, Ruling, Task<ToolOutcome>> act)
{
    public async Task<SkillToolResult> RunAsync(SkillRun run, ActionTag action, CancellationToken ct)
    {
        var by = new Asker(CommandSource.Skill, Policies.Current, FollowUp: false, run.Planned, run.Untrusted, ct); // no skill starts without the wake word
        if (!run.Skill.Tools.Contains(action.Action) || ActionPolicy.RequestFor(action, by) is not { } request) return new("This skill may not use that.", Ok: false);
        var ruling = Ruling.On(request);
        var decision = ruling.Result;
        var clock = Stopwatch.StartNew();
        var result = new SkillToolResult("That didn't work.", Ok: false);
        try
        {
            result = await DecidedAsync();
            if (result.Untrusted) run.Untrusted = true;
            if (result.Ok) run.Used.Add(action.Action);
            return result;
        }
        catch (InputRefusedException ex) { return result = new(ex.Message, Ok: false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { AppPaths.LogError($"Tool {action.Action}", ex); return result; }
        finally { history.ToolCall(run.Phrase, CommandSource.Skill, action.Action, decision.Decision, result.Ok, clock.Elapsed); }

        async Task<SkillToolResult> DecidedAsync()
        {
            if (decision.Decision == PolicyDecision.Block)
            {
                if (run.Planned) Suggest(run.Skill, action);
                return new(decision.Reason, Ok: false);
            }
            TimeSpan waited = default;
            if (decision.Decision == PolicyDecision.AskPhysically && !ToolRegistry.Find(action.Action)!.AsksFirst)
            {
                var yes = await questions.ApproveAsync(request.Action, $"The skill “{run.Skill.SpokenName}” wants to use {action.Action}{(action.Target.Length > 0 ? $" with “{action.Target}”" : "")}. {decision.Reason}", noReply: null).WaitAsync(ct);
                waited = clock.Elapsed;
                if (yes is null) return new("The owner said no.", Ok: false, Waited: waited);
                ruling = Ruling.On(request, yes);
                thinking.Show();
            }
            if (await FactAsync(run, action, ct) is { } fact)
            {
                if (action.Action != "github_status" || !fact.Text.Contains(GitHubSource.Missing[..20], StringComparison.Ordinal)) run.Asked.Add(action.Action);
                return fact;
            }
            run.Asked.Add(action.Action);
            var outcome = await act(action, ruling);
            return new(outcome.Result, !outcome.IsError, Waited: waited);
        }
    }

    /// <summary>The tools only skills have. Null for any other.</summary>
    private async Task<SkillToolResult?> FactAsync(SkillRun run, ActionTag action, CancellationToken ct) => action.Action switch
    {
        "ask_owner" => await AskOwnerAsync(run, action.Target, ct),
        "offer_skill" => await maker.OfferAsync(action.Target, ct),
        "battery" => new(battery()), // for the skill to say, not out loud by itself
        "memory_search" => await notes.FindAsync(action.Target),
        "offer_note" => await notes.OfferAsync(run.Answers, action.Target, ct),
        var other => await facts.ForSkillAsync(other, action.Target, ct),
    };

    private async Task<SkillToolResult> AskOwnerAsync(SkillRun run, string question, CancellationToken ct)
    {
        if (run.Planned) return new("Nobody is there to ask.", Ok: false);
        var clock = Stopwatch.StartNew();
        var answer = new TaskCompletionSource<string?>();
        thinking.Hide(); // or the time to answer wouldn't begin
        var asked = questions.Ask(question, said => FollowUp.IsDone(said) || TextNormalizer.Normalize(said).Length == 0 ? null : () => answer.TrySetResult(said.Trim()), givenUp: () => answer.TrySetResult(null));
        try
        {
            var said = await answer.Task.WaitAsync(ct);
            thinking.Show();
            if (said is null) return new("The owner didn't answer.", Ok: false, Waited: clock.Elapsed);
            run.Answers.Add((question, said));
            return new(said, Waited: clock.Elapsed);
        }
        finally { questions.Drop(asked); }
    }

    /// <summary>A skill that ran by itself wanted more than it may: that's for the owner to do.</summary>
    private void Suggest(Skill skill, ActionTag action) =>
        speaking.Show($"The skill “{skill.SpokenName}” wanted to use {action.Action}{(action.Target.Length > 0 ? $" with “{action.Target}”" : "")}. It may not when it runs by itself, so that's up to you.");
}
