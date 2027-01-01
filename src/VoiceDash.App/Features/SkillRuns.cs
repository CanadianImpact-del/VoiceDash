using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>Has a model carry out a skill, one at a time, and says what came of it. The model may only use the tools that the skill lists.</summary>
internal sealed class SkillRuns(SkillTools tools, SkillList skills, Models models, Notebook notebook, History history, LastRequest lastRequest, Thinking thinking, StopSwitch stop, Speaking speaking,
    TimeProvider clock)
{
    /// <summary>The one that's under way, if any.</summary>
    public SkillRun? Current { get; private set; }
    /// <summary>Another one is, or none, or it goes on with another model.</summary>
    public event Action? Changed;

    /// <param name="words">What the owner said for {words}.</param>
    /// <param name="phrase">What started it, by its number in the history.</param>
    /// <param name="planned">It runs by itself. Nobody waits for it, so it's done without a word.</param>
    /// <returns>False when it didn't get to run, or didn't finish.</returns>
    public async Task<bool> RunAsync(Skill skill, string words, long? phrase, bool planned)
    {
        var usable = models.For(skill, planned, out var missing);
        if (usable.Count == 0) { if (!planned) speaking.Reply(missing); return false; }
        Current?.Stop.Cancel();
        lastRequest.Join();
        var pressed = stop.Token;
        using var ending = new CancellationTokenSource();
        var run = Current = new SkillRun(skill, planned, phrase, ending);
        if (!planned) thinking.Begin(ending);
        Changed?.Invoke();
        var by = new Asker(CommandSource.Skill, Policies.Current, FollowUp: false, planned, Untrusted: false, ending.Token);
        SkillResult result;
        try
        {
            result = await SkillRunner.RunAsync(skill, words, clock.GetLocalNow(), [.. usable.Select(begin => (Func<ISkillTalk>)(() => With(run, begin(by))))],
                (action, ct) => tools.RunAsync(run, action, ct), new SkillLimits(), ending.Token);
        }
        finally
        {
            if (ReferenceEquals(Current, run)) Current = null;
            thinking.End(ending);
            Changed?.Invoke();
        }
        history.SkillRun(skill.Name, planned, result);
        _ = skills.RefreshAsync();
        Tell(run, result, pressed);
        return result.Outcome == SkillOutcome.Done;
    }

    private ISkillTalk With(SkillRun run, ISkillTalk talk)
    {
        run.Model = talk.Model;
        run.WentToClaude |= talk.Model == LastRequest.Claude;
        if (!run.Planned) thinking.Show(local: talk.Model != LastRequest.Claude);
        Changed?.Invoke();
        return talk;
    }

    // ---------- what came of it ----------

    private void Tell(SkillRun run, SkillResult result, CancellationToken pressed)
    {
        lastRequest.Handled($"{run.Skill.SpokenName}{(run.Model is { } m ? $", with {m}" : "")}{(result.Outcome == SkillOutcome.Done ? "" : ", not finished")}",
            run.WentToClaude ? "what it found" : null);
        if (run.Planned) _ = KeepAsync(run.Skill, result);
        else speaking.Reply(result.Text, pressed);
        if (result.Model is not null)
            speaking.Show($"{Wording.Capitalize(run.Skill.SpokenName)}, worded by {result.Model}" +
                (run.Used.Count > 0 ? $", with {string.Join(", ", run.Used.Distinct())}." : ".") + (result.Model == "Claude" ? " What it found went to Claude." : " Nothing went to Claude."));
    }

    /// <summary>What it found while nobody was there: shown and saved, not spoken.</summary>
    private async Task KeepAsync(Skill skill, SkillResult result)
    {
        speaking.Show($"{Wording.Capitalize(skill.SpokenName)}: {result.Text}");
        if (result.Outcome != SkillOutcome.Done) return;
        speaking.Notify(Wording.Capitalize(skill.SpokenName), "It ran as scheduled. The result is in VoiceDash.");
        var (folder, name) = (notebook.Folder, $"{clock.GetLocalNow():yyyy-MM-dd} {skill.SpokenName}");
        try { await Task.Run(() => folder.SaveOutput(name, $"# {Wording.Capitalize(skill.SpokenName)}\n\n{WikiTidy.Escape(result.Text)}")); }
        catch (MemoryException ex) { AppPaths.LogError("Saving a result", ex); }
    }
}
