using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Make a skill for my tea": Claude writes one, the owner is shown all of it, and a click saves it. That click is also its approval.</summary>
internal sealed class SkillMaker(SkillList skills, Models models, LastRequest lastRequest, WhoAsks who, Thinking thinking, Questions questions, Speaking speaking)
{
    public async Task<bool> MakeAsync(string wish)
    {
        using var job = thinking.Begin();
        thinking.Show(local: false);
        try { return await DraftAsync(wish, "Okay, I won't save it.", job.Token); }
        catch (OperationCanceledException) { return false; }
        finally { thinking.End(job); }
    }

    /// <summary>For a skill that thinks the owner could use another one.</summary>
    public async Task<SkillToolResult> OfferAsync(string wish, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        bool saved = await DraftAsync(wish, noReply: null, ct);
        thinking.Show();
        return new(saved ? "The owner saved it." : "It wasn't saved: the owner said no, or it couldn't be made, for example because there is one like it. They were told which.", saved, Waited: clock.Elapsed);
    }

    private async Task<bool> DraftAsync(string wish, string? noReply, CancellationToken ct)
    {
        var allowed = ActionPolicy.Decide(new PolicyRequest(PolicyAction.MakeSkill, who.Owner));
        if (allowed.Decision == PolicyDecision.Block) { speaking.Reply(allowed.Reason); return false; }
        if (Privacy.Filter.Clean(wish).Found) { speaking.Reply(Privacy.SecretInQuestion); return false; }
        if (!models.ClaudeReady) { speaking.Reply("I need Claude to write a skill, and it isn't set up."); return false; }
        (Skill Skill, byte[] File) draft;
        try
        {
            using var claude = models.BeginClaude();
            lastRequest.Handled("a new skill, with Claude", "what you asked for");
            var lines = new List<SkillLine> { new(false, "The owner's wish: " + System.Text.Json.JsonSerializer.Serialize(wish)) };
            for (int attempt = 0; ; attempt++)
            {
                var reply = await claude.NextAsync(SkillDraft.SystemPrompt(), lines, [], ct);
                ct.ThrowIfCancellationRequested();
                lines.Add(new(true, reply));
                try
                {
                    draft = SkillDraft.Read(reply);
                    if (skills.Read().Skills.Any(s => s.Name == draft.Skill.Name) || Directory.Exists(Path.Combine(SkillList.Folder, draft.Skill.Name))) throw new SkillException($"There is already a skill called {draft.Skill.SpokenName}.");
                    if (draft.Skill.Triggers.FirstOrDefault(t => skills.Taken(t.Replace(Skill.Words, "something")) is not null || skills.Read().Find(t.Replace(Skill.Words, "something")) is not null) is { } used)
                        throw new SkillException($"“{used}” already means something else.");
                    break;
                }
                catch (SkillException ex) when (attempt == 0) { lines.Add(new(false, ex.Message + " Try once more.")); }
            }
        }
        catch (SkillException ex) { speaking.Reply(ex.Message); return false; }
        catch (ClaudeCodeException ex) { speaking.Reply(ex.Message); return false; }
        catch (Exception ex) when (ex is not OperationCanceledException) { AppPaths.LogError("Writing a skill", ex); speaking.Reply("I couldn't write that skill."); return false; }

        if (await questions.ApproveAsync(PolicyAction.MakeSkill, $"Save this new skill, “{draft.Skill.SpokenName}”?\n\n{draft.Skill.ForApproval()}", noReply).WaitAsync(ct) is null) return false;
        try { SkillLibrary.Save(SkillList.Folder, draft.Skill, draft.File); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SkillException)
        {
            AppPaths.LogError("Saving a skill", ex);
            speaking.Reply(ex is SkillException ? ex.Message : "I couldn't save it.");
            return false;
        }
        skills.Approve(draft.Skill);
        _ = skills.RefreshAsync();
        speaking.Reply($"Saved. Say “{draft.Skill.Triggers[0].Replace(Skill.Words, "something")}” to run it.");
        return true;
    }
}
