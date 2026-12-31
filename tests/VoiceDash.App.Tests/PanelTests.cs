using System.Windows;
using System.Windows.Controls;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class PanelTests
{
    [Fact]
    public void Says_what_handled_it_and_what_left_the_pc() => Rig.Run(async rig =>
    {
        rig.Settings.HomeCity = "Toronto";
        await rig.Say("Dwayne, what time is it?");
        Assert.Equal("Last request: a command, without a model. Nothing left this PC.", rig.Center.Dashboard.LastHandled);
        await rig.Say("Dwayne, what's the weather?");
        await rig.Until(() => rig.Center.Dashboard.LastHandled.Contains("weather service"), "the weather");
        await rig.Say("Dwayne, search for cats");
        Assert.Contains("a website in your browser", rig.Center.Dashboard.LastHandled);
        await rig.Say("Dwayne, why is the sky blue?");
        await rig.Until(() => rig.Center.Dashboard.LastHandled == "Last request: Claude. Left this PC: your question, to Claude.", "Claude");
        await rig.Say("Dwayne, my password is purple monkey 42, is it good?");
        await rig.Until(() => rig.Center.Dashboard.LastHandled == "Last request: no model. Nothing left this PC.", "held back");

        rig.Code.SkillReplies.Enqueue("""{"kind":"tool","name":"git_activity","args":{}}""");
        rig.Code.SkillReplies.Enqueue("""{"kind":"answer","text":"All done."}""");
        await rig.Say("Dwayne, run my standup");
        await rig.Until(() => rig.Center.Dashboard.LastHandled == "Last request: standup, with Claude. Left this PC: what it found, to Claude.", "a skill");
        Assert.Equal("Nothing is running", rig.Center.Dashboard.RunningNow);
        await rig.Say("Dwayne, give me my brief");
        await rig.Until(() => rig.Center.Dashboard.LastHandled == "Last request: morning brief, without a model. Left this PC: your city, to the weather service; a request for the headlines, to CBC.", "the brief");
    });

    [Fact]
    public void Opens_only_pages_on_GitHub_and_CBC() => Rig.Run(rig =>
    {
        foreach (var link in new[] { "http://github.com/a", "https://github.com.evil.test/a", "https://cbc.ca.evil.test/a", "file:///c:/x.exe", "calc", "" }) rig.Center.Opener.Link(link);
        Assert.Empty(rig.Actions);
        rig.Center.Opener.Link("https://github.com/a/b/pull/1");
        Assert.Single(rig.Actions);
        rig.Center.Opener.Link("https://www.cbc.ca/news/a");
        Assert.Equal(2, rig.Actions.Count());
        return Task.CompletedTask;
    });
}
