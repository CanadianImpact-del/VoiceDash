using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>The way to start a skill, whoever wants it: the rules have to allow it, and a file that's new or has changed needs the owner's click.</summary>
internal sealed class SkillStarter(SkillList skills, SkillRuns runs, BriefReader brief, History history, WhoAsks who, StopSwitch stop, Questions questions, Speaking speaking)
{
    /// <param name="words">What the owner said for {words}.</param>
    /// <param name="planned">It runs by itself. Nobody is there, so what it can't do is left without a word.</param>
    /// <returns>False when it didn't get to run, or didn't finish.</returns>
    public async Task<bool> RunAsync(Skill skill, string words, CommandSource source, bool planned = false)
    {
        var phrase = planned ? null : history.Current; // others may come while it runs
        if (skills.IsOff(skill)) { speaking.Reply($"The {skill.SpokenName} skill is turned off. Say “turn on the {skill.SpokenName} skill” first."); return false; }
        var trust = new SkillTrust(skill.BuiltIn, skill.Hash, skills.Approved(skill));
        var allowed = ActionPolicy.Decide(new PolicyRequest(PolicyAction.RunSkill, who.InPhrase(source, stop.Token), Skill: trust));
        if (allowed.Decision == PolicyDecision.Block) { if (!planned) speaking.Reply(allowed.Reason); return false; }
        if (skill is { BuiltIn: true, Name: MorningBrief.Name }) return await brief.ReadAsync(); // put together by code
        if (allowed.Decision != PolicyDecision.Allow)
        {
            if (planned) return false; // nobody is there to look at it
            if (await questions.ApproveAsync(PolicyAction.RunSkill, $"Let the skill “{skill.SpokenName}” run? {allowed.Reason}\n\n{skill.ForApproval()}") is null) return false;
            skills.Approve(skill);
        }
        return await runs.RunAsync(skill, words, phrase, planned);
    }

    /// <summary>One is under way, whoever started it.</summary>
    public bool Running => runs.Current is not null;

    /// <summary>Stops the one that the owner started. False when there is none.</summary>
    public bool Stop()
    {
        if (runs.Current is not { Planned: false } run) return false;
        questions.CancelClick("Stopped");
        run.Stop.Cancel();
        return true;
    }
}
