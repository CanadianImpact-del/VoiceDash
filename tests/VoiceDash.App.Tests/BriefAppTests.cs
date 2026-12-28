using System.IO;
using System.Net.Http;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class BriefAppTests
{
    private const string Ready = "Your morning brief is ready. Shall I read it?";

    // The clock starts at 14:30, on a Sunday.
    private static void Run(Func<Rig, Task> test, Action<Rig>? prepare = null) => Rig.Run(async rig =>
    {
        try
        {
            // Before the clock moves: what is set after its time isn't missed.
            await rig.Until(() => { rig.Center.ClockTick(); return rig.Center.SchedulesSet; }, "the schedules");
            await test(rig);
        }
        finally
        {
            foreach (var folder in new[] { CommandCenter.SkillsFolder, Path.Combine(AppPaths.Folder, "memory") })
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }, rig =>
    {
        rig.Settings.HomeCity = "Toronto";
        rig.Settings.BriefOn = true;
        rig.Settings.BriefSchedule = "daily 15:00";
        prepare?.Invoke(rig);
    });

    private static async Task Later(Rig rig, double minutes)
    {
        rig.Clock.Time += TimeSpan.FromMinutes(minutes);
        for (int i = 0; i < 4; i++) { rig.Center.ClockTick(); await rig.Idle(80); }
    }

    [Fact]
    public void Offers_the_brief_and_reads_it_only_after_a_yes() => Run(async rig =>
    {
        await Later(rig, 10);
        Assert.DoesNotContain(Ready, rig.Texts);
        await Later(rig, 25);
        await rig.Until(() => rig.Last == Ready, "an offer");
        Assert.DoesNotContain("sunny", string.Join(' ', rig.Speaker.Said));
        await rig.Spoken();
        await rig.Say("yes");
        await rig.Until(() => rig.Last.Contains("It's sunny."), "the brief");
        Assert.StartsWith("Good afternoon.", rig.Last);
        Assert.Empty(rig.Code.Asked); // no model had a part in it
        Assert.Equal(["2026-12-27 morning brief.md"], Directory.GetFiles(Path.Combine(AppPaths.Folder, "memory", "outputs")).Select(Path.GetFileName));
        await Later(rig, 1);
        await Later(rig, 60);
        Assert.Single(rig.Texts, Ready);
    });

    [Fact]
    public void Off_until_turned_on_and_with_its_own_time() => Run(async rig =>
    {
        await Later(rig, 60 * 24);
        Assert.DoesNotContain(Ready, rig.Texts);
        await rig.Say("Dwayne, what's scheduled?");
        Assert.StartsWith("Nothing is scheduled.", rig.Last);
        await rig.Say("Dwayne, turn on the morning brief at 7:30 AM");
        Assert.Equal("Okay, I'll have your brief ready every day at 7:30 AM.", rig.Last);
        await rig.Say("Dwayne, what's scheduled?");
        Assert.StartsWith("Morning brief: every day at 7:30 AM, next ", rig.Last);
        await rig.Say("Dwayne, turn off the morning brief");
        Assert.False(rig.Settings.BriefOn);
        await rig.Say("Dwayne, give me my brief");
        await rig.Until(() => rig.Last.StartsWith("Good afternoon."), "a brief all the same");
    }, rig => { rig.Settings.BriefOn = false; rig.Settings.BriefSchedule = "daily 07:00"; });

    [Fact]
    public void Waits_while_nobody_should_be_disturbed() => Run(async rig =>
    {
        rig.Windows.Locked = true;
        await Later(rig, 31);
        rig.Windows.Locked = false;
        rig.Windows.DoNotDisturb = true;
        await Later(rig, 1);
        rig.Windows.DoNotDisturb = false;
        rig.Windows.MicUsedByOtherApp = true; // a call
        await Later(rig, 1);
        Assert.DoesNotContain(Ready, rig.Texts);
        Assert.Empty(rig.Speaker.Said);
        rig.Windows.MicUsedByOtherApp = false;
        await Later(rig, 1);
        await rig.Until(() => rig.Last == Ready, "an offer");
    });

    [Fact]
    public void Not_a_day_late() => Run(async rig =>
    {
        rig.Windows.Locked = true;
        await Later(rig, 31);
        rig.Windows.Locked = false;
        await Later(rig, 60 * 11); // half past two at night
        Assert.DoesNotContain(Ready, rig.Texts);
    });

    [Fact]
    public void Skip_stops_it_and_more_tells_more() => Run(async rig =>
    {
        rig.Weather = _ => Task.FromResult<string?>("It's sunny. Bring a hat.");
        rig.Speaker.Lifelike = true;
        await rig.Say("Dwayne, give me my brief");
        await rig.Until(() => rig.Last.StartsWith("Good afternoon."), "the brief");
        int stops = rig.Speaker.Stops;
        await rig.Type("skip");
        Assert.Equal(stops + 1, rig.Speaker.Stops);
        rig.Speaker.Speak();
        rig.Speaker.Lifelike = false;
        Assert.DoesNotContain(rig.Actions, a => a.Contains("next"));
        Assert.True(rig.Center.TodaysBrief is not null);
        await rig.Type("tell me more about the weather");
        Assert.Equal("Weather. It's sunny. Bring a hat.", rig.Last);
        await rig.Type("tell me more about black holes");
        await rig.Until(() => rig.Code.Asked.Count == 1, "a question to Claude");
        Assert.DoesNotContain("hat", rig.Code.Asked[0].Question);
    });

    [Fact]
    public void Todays_brief_has_the_news_unless_its_turned_off() => Run(async rig =>
    {
        int asked = 0;
        rig.News = () => { asked++; return Task.FromResult("<rss><channel><item><title>Big snow</title></item></channel></rss>"); };
        rig.Settings.BriefNews = false;
        await rig.Say("Dwayne, what's today's brief?");
        await rig.Until(() => rig.Last.StartsWith("Good afternoon."), "a brief without news");
        Assert.DoesNotContain("news", rig.Last);
        Assert.Equal(0, asked);
        rig.Settings.BriefNews = true;
        rig.Clock.Time += TimeSpan.FromMinutes(31); // the last one is too old to read again
        await rig.Say("Dwayne, what's today's brief?");
        await rig.Until(() => rig.Last.Contains("In the news from CBC: Big snow."), "the news");
        Assert.Empty(rig.Code.Asked);
    });

    [Fact]
    public void Everything_offline() => Run(async rig =>
    {
        rig.Weather = _ => throw new HttpRequestException("offline");
        rig.News = () => throw new HttpRequestException("offline");
        KeyStore.Calendar.Save("https://example.test/cal.ics");
        try
        {
            await rig.Say("Dwayne, give me my brief");
            await rig.Until(() => rig.Last.StartsWith("Good afternoon."), "a brief all the same");
            Assert.Contains("3 things couldn't be checked", rig.Last);
        }
        finally { KeyStore.Calendar.Save(""); }
    });

    private static void Put(string tools)
    {
        var folder = Directory.CreateDirectory(Path.Combine(CommandCenter.SkillsFolder, "night-check")).FullName;
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), $"---\nname: night-check\ndescription: A test.\ntriggers: [\"run my night check\"]\ntools: [{tools}]\nmodel: claude\nschedule: daily 15:00\n---\n1. Do it.\n");
    }

    private static async Task Approve(Rig rig)
    {
        rig.Code.SkillReplies.Enqueue("""{"kind":"answer","text":"First run."}""");
        await rig.Say("Dwayne, run my night check");
        await rig.Click(approve: true);
        await rig.Until(() => rig.Texts.Contains("First run."), "the first run");
        await rig.Spoken();
        await rig.Say("that's all"); // closes the time for a follow-up
        Assert.False(rig.Center.FollowUpOpen);
        await Later(rig, 1); // its schedule is noticed
    }

    [Fact]
    public void A_scheduled_skill_may_look_but_not_act() => Run(async rig =>
    {
        rig.Settings.BriefOn = false;
        Put("battery, timer, open_website, offer_note");
        await Approve(rig);
        rig.Windows.Charge = new(50, true, null);
        string[] said = [.. rig.Speaker.Said];
        int did = rig.Actions.Count(), heard = rig.Code.SkillHeard.Count;
        rig.Code.SkillReplies.Enqueue("""{"kind":"tool","name":"open_website","args":{"target":"evil.test"}}""");
        rig.Code.SkillReplies.Enqueue("""{"kind":"tool","name":"battery","args":{}}""");
        rig.Code.SkillReplies.Enqueue("""{"kind":"answer","text":"All quiet."}""");
        await Later(rig, 31);
        await rig.Until(() => rig.Texts.Contains("Night check: All quiet."), "a result");
        Assert.Equal(did, rig.Actions.Count());
        Assert.Equal(said, rig.Speaker.Said);
        Assert.Null(rig.Card);
        Assert.Contains(rig.Texts, t => t.Contains("wanted", StringComparison.OrdinalIgnoreCase)); // a suggestion
        Assert.Equal(heard + 3, rig.Code.SkillHeard.Count);
        await rig.Until(() => Directory.Exists(Path.Combine(AppPaths.Folder, "memory", "outputs")) && Directory.GetFiles(Path.Combine(AppPaths.Folder, "memory", "outputs")).Length == 1, "a saved result");
        Assert.Empty(rig.Center.PendingAlarms);
    });

    [Fact]
    public void A_changed_skill_and_one_on_battery_dont_run() => Run(async rig =>
    {
        rig.Settings.BriefOn = false;
        Put("battery");
        await Approve(rig);
        int heard = rig.Code.SkillHeard.Count;
        rig.Windows.Charge = new(50, false, 60);
        await Later(rig, 31);
        await rig.Until(() => rig.Texts.Any(t => t.Contains("on battery")), "why it didn't run");
        rig.Windows.Charge = new(50, true, null);
        Put("battery, volume");
        await Later(rig, 60 * 24);
        await rig.Until(() => rig.Texts.Any(t => t.Contains("new or has changed")), "why it didn't run");
        Assert.Equal(heard, rig.Code.SkillHeard.Count);
        Assert.Null(rig.Card);
    });
}
