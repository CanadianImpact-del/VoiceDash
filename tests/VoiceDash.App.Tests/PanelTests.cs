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
        Assert.Equal("Last request: a command, without a model. Nothing left this PC.", rig.Center.LastHandled);
        await rig.Say("Dwayne, what's the weather?");
        await rig.Until(() => rig.Center.LastHandled.Contains("weather service"), "the weather");
        await rig.Say("Dwayne, search for cats");
        Assert.Contains("a website in your browser", rig.Center.LastHandled);
        await rig.Say("Dwayne, why is the sky blue?");
        await rig.Until(() => rig.Center.LastHandled == "Last request: Claude. Left this PC: your question, to Claude.", "Claude");
        await rig.Say("Dwayne, my password is purple monkey 42, is it good?");
        await rig.Until(() => rig.Center.LastHandled == "Last request: no model. Nothing left this PC.", "held back");

        rig.Code.SkillReplies.Enqueue("""{"kind":"tool","name":"git_activity","args":{}}""");
        rig.Code.SkillReplies.Enqueue("""{"kind":"answer","text":"All done."}""");
        await rig.Say("Dwayne, run my standup");
        await rig.Until(() => rig.Center.LastHandled == "Last request: standup, with Claude. Left this PC: what it found, to Claude.", "a skill");
        Assert.Equal("Nothing is running", rig.Center.RunningNow);
        await rig.Say("Dwayne, give me my brief");
        await rig.Until(() => rig.Center.LastHandled == "Last request: morning brief, without a model. Left this PC: your city, to the weather service; a request for the headlines, to CBC.", "the brief");
    });

    [Fact]
    public void Shows_whats_coming_and_every_panel_can_be_hidden() => Rig.Run(async rig =>
    {
        await rig.Type("set a timer for 10 minutes for the pasta");
        await rig.Type("remind me tomorrow at 4 pm to call Sam");
        Assert.Equal([new("Pasta timer", "10:00"), new("call Sam", "4 PM tomorrow")], rig.Center.Upcoming);
        rig.Clock.Time += TimeSpan.FromSeconds(61);
        Assert.Equal("8:59", rig.Center.Upcoming[0].When);

        var panels = new DashboardPanels { DataContext = rig.Center };
        panels.Measure(new Size(1500, 400));
        panels.Arrange(new Rect(0, 0, 1500, 400));
        await rig.Idle();
        panels.Tick();
        Assert.Equal(2, panels.TimerList.Items.Count);
        foreach (var (id, _) in CommandCenter.Panels)
        {
            int before = panels.Row.Children.Cast<Border>().Count(b => b.Visibility == Visibility.Visible);
            rig.Center.ShowPanel(id, false);
            Assert.Equal(before - 1, panels.Row.Children.Cast<Border>().Count(b => b.Visibility == Visibility.Visible));
        }
        Assert.Equal(4, AppSettings.Load().HiddenPanels.Count); // also after a restart
        rig.Center.ShowPanel("brief", true);
        Assert.True(rig.Center.ShowBriefPanel);
    });

    [Fact]
    public void Opens_only_pages_on_GitHub_and_CBC() => Rig.Run(rig =>
    {
        foreach (var link in new[] { "http://github.com/a", "https://github.com.evil.test/a", "https://cbc.ca.evil.test/a", "file:///c:/x.exe", "calc", "" }) rig.Center.OpenLink(link);
        Assert.Empty(rig.Actions);
        rig.Center.OpenLink("https://github.com/a/b/pull/1");
        Assert.Single(rig.Actions);
        rig.Center.OpenLink("https://www.cbc.ca/news/a");
        Assert.Equal(2, rig.Actions.Count());
        return Task.CompletedTask;
    });
}
