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

    [Theory]
    [InlineData("run my standup", "standup", "")]
    [InlineData("give me my brief", "morning-brief", "")]
    [InlineData("what's today's brief?", "morning-brief", "")]
    [InlineData("What is today's brief", "morning-brief", "")]
    [InlineData("give me my daily brief", "morning-brief", "")]
    [InlineData("how is voicedash going", "project-status", "voicedash")]
    [InlineData("what's the status of the website", "project-status", "the website")]
    [InlineData("wrap up my day", "wrap-up", "")]
    [InlineData("learn my week", "learn-my-week", "")]
    public void Phrases(string said, string skill, string words)
    {
        var found = Library().Find(said);
        Assert.Equal((skill, words), (found!.Value.Skill.Name, found.Value.Words));
    }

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
