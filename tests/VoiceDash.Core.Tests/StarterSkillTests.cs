namespace VoiceDash.Core.Tests;

public class StarterSkillTests
{
    private static SkillLibrary Library() => SkillLibrary.Load(Path.Combine(Path.GetTempPath(), "voicedash-none"), _ => null);

    [Fact]
    public void All_five_are_there_and_every_phrase_works()
    {
        var all = Library();
        Assert.Empty(all.Problems);
        Assert.Equal(["learn-my-week", "morning-brief", "project-status", "standup", "wrap-up"], all.Skills.Select(s => s.Name));
        Assert.All(all.Skills, s => { Assert.True(s.BuiltIn); Assert.Null(s.Schedule); });
    }

    [Fact]
    public void Phrases() => Each(
    [
        ("run my standup", "standup", ""), ("what's today's brief?", "morning-brief", ""),
        ("how is voicedash going", "project-status", "voicedash"), ("wrap up my day", "wrap-up", "")
    ], (said, skill, words) =>
    {
        var found = Library().Find(said);
        Assert.Equal((skill, words), (found!.Value.Skill.Name, found.Value.Words));
    });

    [Fact]
    public void They_only_look_except_for_what_the_owner_is_shown()
    {
        foreach (var skill in Library().Skills)
        {
            var acts = skill.Tools.Where(t => ToolRegistry.Find(t)!.Risk != ToolRisk.Read).Order().ToArray();
            Assert.Equal(skill.Name switch { "wrap-up" => ["offer_note"], "learn-my-week" => ["offer_note", "offer_skill"], _ => [] }, acts);
            Assert.All(acts, a => Assert.False(ActionPolicy.Decide(new PolicyRequest(ActionPolicy.Of(new ActionTag(a, "x"))!.Value, Asking.By(CommandSource.Skill))).Decision == PolicyDecision.Allow));
        }
    }
}
