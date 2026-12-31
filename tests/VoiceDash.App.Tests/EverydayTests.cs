using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class FollowUpWindowTests
{
    [Fact]
    public void A_question_after_an_answer_needs_no_wake_word() => Rig.Run(async rig =>
    {
        await rig.Say("why is the sky blue");
        Assert.Empty(rig.Code.Asked);

        await rig.Say("Dwayne, why is the sky blue?");
        await rig.Until(() => rig.Speaker.IsSpeaking, "the answer");
        Assert.False(rig.Center.FollowUpOpen); // not before the voice has stopped
        await rig.Spoken();
        Assert.True(rig.Center.FollowUpOpen);
        Assert.Equal(8, rig.Center.FollowUpSeconds);
        Assert.True(rig.Center.MicLive);

        await rig.Say("And what about at sunset?");
        Assert.Equal(2, rig.Code.Asked.Count);
        await rig.Until(() => rig.Speaker.IsSpeaking, "the second answer");
        Assert.False(rig.Center.FollowUpOpen);
        await rig.Spoken();
        Assert.True(rig.Center.FollowUpOpen); // the answer opens it again
    }, rig => rig.Speaker.Lifelike = true);

    [Theory]
    [InlineData("open notepad")]
    [InlineData("close notepad")]
    [InlineData("type hello")]
    [InlineData("press enter")]
    [InlineData("volume up")]
    [InlineData("lock the pc")]
    [InlineData("update yourself")]
    [InlineData("set a timer for ten minutes")]
    [InlineData("what time is it and open notepad")]
    public void Nothing_that_acts_works_without_it(string words) => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        await rig.Say(words);
        Assert.Empty(rig.Actions);
        Assert.Empty(rig.Center.PendingAlarms);
        Assert.Equal((50, false), rig.Windows.Sound);
        Assert.Null(rig.Card);
        Assert.Equal("Say “Dwayne” first for that.", rig.Last);
        Assert.DoesNotContain(rig.Texts, t => t.Contains(words));
        await rig.Say("Dwayne, volume up");
        Assert.Equal((60, false), rig.Windows.Sound);
    });

    [Fact]
    public void The_page_isnt_sent_without_it() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = (new Uri("http://garden.test/"), "Tomatoes", "Chrome");
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        await rig.Say("what does this page say?");
        Assert.Equal("Say “Dwayne” first for that.", rig.Last);
        Assert.Empty(rig.Code.Asked);
        await rig.Say("Dwayne, what does this page say?");
        await rig.Until(() => rig.Code.Asked.Count == 1, "asking");
    }, pages: ListeningAndPrivacyTests.Pages(_ => $"<title>T</title><p>{ListeningAndPrivacyTests.LongText}</p>"));

    [Fact]
    public void Talk_in_the_room_is_forgotten() => Rig.Run(async rig =>
    {
        rig.Settings.LogHeardWords = true;
        rig.Center.ApplySettings();
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        int before = rig.Center.Log.Count;
        foreach (var talk in new[] { "Thank you.", "Yes.", "I saw Maria at the doctor's yesterday.", "So.", "The zebra money is in the drawer." }) await rig.Say(talk);
        Assert.Equal(before, rig.Center.Log.Count);
        Assert.Empty(rig.Code.Asked);
        Assert.True(rig.Center.FollowUpOpen);
        Assert.DoesNotContain("zebra", File.ReadAllText(Path.Combine(AppPaths.Folder, "voice.log")));
    });

    /// <summary>Someone else's question may reach Claude, but whatever comes back can't act.</summary>
    [Fact]
    public void Claude_cant_act_on_a_follow_up() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        rig.Code.Actions.AddRange([new("launch_app", "Notepad"), new("volume", "up"), new("timer", "10 minutes"), new("lock_pc", ""), new("open_website", "example.com"), new("volume", "mute")]);
        rig.Code.FromElsewhere = true;
        await rig.Say("Can you do something nice for me?");
        await rig.Until(() => rig.Code.Outcomes.Count == 6, "all of it");
        Assert.Equal([true, true, true, true, true, false], rig.Code.Outcomes.Select(o => o.IsError));
        Assert.Equal(["mute"], rig.Actions); // which is fine
        Assert.Equal((50, true), rig.Windows.Sound);
        Assert.Empty(rig.Center.PendingAlarms);

        rig.Code.Outcomes.Clear();
        await rig.Say("Dwayne, tell me a story"); // with the name everything works again
        await rig.Until(() => rig.Code.Outcomes.Count == 6, "all of it again");
        Assert.All(rig.Code.Outcomes, o => Assert.False(o.IsError, o.Result));
    });

    [Theory]
    [InlineData("stop")]
    [InlineData("That's all.")]
    public void Stop_closes_the_window(string words) => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        await rig.Say(words);
        Assert.False(rig.Center.FollowUpOpen);
        await rig.Say("what about tomorrow then");
        Assert.Empty(rig.Code.Asked);
    });

    [Fact]
    public void Mute_time_and_other_apps_close_it() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        rig.Center.ToggleMute();
        Assert.False(rig.Center.FollowUpOpen);
        rig.Center.ToggleMute();

        rig.Windows.MicUsedByOtherApp = true; // a call
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        Assert.False(rig.Center.FollowUpOpen);
        rig.Windows.MicUsedByOtherApp = false;

        rig.Settings.FollowUpSeconds = 3;
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        Assert.True(rig.Center.FollowUpOpen);
        rig.Clock.Time += TimeSpan.FromSeconds(2);
        await rig.Until(() => rig.Center.FollowUpSeconds == 1, "one second left");
        Assert.True(rig.Center.FollowUpOpen);
        rig.Clock.Time += TimeSpan.FromSeconds(1);
        await rig.Until(() => !rig.Center.FollowUpOpen, "The window should close by itself");
        await rig.Say("what about tomorrow then");
        Assert.Empty(rig.Code.Asked);
    });

    [Fact]
    public void Off_in_restricted_and_when_turned_off() => Rig.Run(async rig =>
    {
        async Task Never()
        {
            rig.Center.ApplySettings();
            await rig.Say("Dwayne, what time is it?");
            await rig.Spoken();
            Assert.False(rig.Center.FollowUpOpen);
        }
        rig.Settings.FollowUp = false;
        await Never();
        rig.Settings.FollowUp = null;
        rig.Settings.Profile = "restricted";
        await Never();
        rig.Settings.FollowUp = true;
        rig.Policy.Values[PolicyRules.AllowWakeWord] = 0; // an organization that doesn't want an open microphone
        rig.Center.ApplySettings();
        rig.Center.PushToTalk();
        await rig.Say("what time is it");
        await rig.Spoken();
        Assert.False(rig.Center.FollowUpOpen);
    });
}

public class LogLinesTests
{
    [Fact]
    public void Only_the_latest_lines_stay_and_whatever_is_still_open()
    {
        static LogEntry Line(string text) => new(Who.VoiceDash, text, spoken: false);
        LogEntry coming = new(Who.Claude, "", spoken: false) { IsPending = true }, click = Line("Approve?"), question = Line("Close it?");
        click.AwaitingClick = question.AwaitingAnswer = true;
        var log = new LogLines { Line("oldest"), coming, Line("old"), click, question };
        for (int i = 1; i <= LogLines.Most; i++) log.Add(Line($"{i}"));
        Assert.Equal(LogLines.Most, log.Count);
        Assert.Equal([coming, click, question], log.Take(3));
        Assert.Equal(["4", "300"], [log[3].Text, log[^1].Text]);

        coming.IsPending = click.AwaitingClick = question.AwaitingAnswer = false;
        for (int i = 0; i < 3; i++) log.Add(Line("new"));
        Assert.Equal("4", log[0].Text);
        Assert.Equal(LogLines.Most, log.Count);
    }
}

public class EverydayTests
{
    // ---------- timers and reminders ----------

    [Fact]
    public void A_timer_goes_off_once_and_opens_no_window() => Rig.Run(async rig =>
    {
        var shown = new List<string>();
        rig.Center.NotificationRequested += (title, text) => shown.Add($"{title}: {text}");
        await rig.Say("Dwayne, set a pasta timer for 12 minutes");
        Assert.Equal("Pasta timer set for 12 minutes.", rig.Last);
        await rig.Type("set a timer for an hour");
        rig.Clock.Time += TimeSpan.FromMinutes(5);
        await rig.Type("how long is left on the pasta timer");
        Assert.Equal("7 minutes left on your pasta timer.", rig.Last);
        await rig.Type("how long is left");
        Assert.Equal("You have 2 timers. Pasta timer: 7 minutes left. 1 hour timer: 55 minutes left.", rig.Last);
        await rig.Spoken();

        rig.Windows.DoNotDisturb = true; // timers are heard anyway
        rig.Clock.Time += TimeSpan.FromMinutes(7);
        rig.Center.ClockTick();
        rig.Center.ClockTick();
        Assert.Equal(["Timer: Your pasta timer is done."], shown);
        Assert.Equal("Your pasta timer is done.", rig.Speaker.Said[^1]);
        Assert.Contains("chime", rig.Windows.Did);
        await rig.Spoken();
        Assert.False(rig.Center.FollowUpOpen);

        await rig.Type("cancel the timer");
        Assert.Equal("Cancelled the 1 hour timer.", rig.Last);
        Assert.Empty(rig.Center.PendingAlarms);
    });

    [Fact]
    public void Reminders_repeat_the_time_and_ask_when_it_is_unclear() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, remind me at 4 to call Sam");
        Assert.Equal("Okay, 4 PM: call Sam.", rig.Last);

        await rig.Say("Dwayne, remind me at 7 to water the plants");
        Assert.Equal("7 AM tomorrow, or 7 PM? Morning or evening?", rig.Last);
        await rig.Spoken();
        Assert.True(rig.Center.FollowUpOpen);
        int before = rig.Center.Log.Count;
        await rig.Say("what's the weather"); // only an answer to the question counts
        await rig.Say("open notepad");
        Assert.Equal(before, rig.Center.Log.Count);
        await rig.Say("In the evening.");
        Assert.Equal("Okay, 7 PM: water the plants.", rig.Last);

        await rig.Say("Dwayne, remind me to pay rent");
        Assert.Equal("When should I remind you?", rig.Last);
        await rig.Spoken();
        await rig.Say("Friday at noon.");
        Assert.Equal("Okay, 12 PM on Friday: pay rent.", rig.Last);

        await rig.Type("what are my reminders");
        Assert.Equal("You have 3 reminders: 4 PM, call Sam; 7 PM, water the plants; 12 PM on Friday, pay rent.", rig.Last);
        await rig.Type("cancel the reminder about sam");
        Assert.Equal(2, rig.Center.PendingAlarms.Count);
        await rig.Type("cancel the reminder");
        Assert.StartsWith("Which one:", rig.Last);
        await rig.Type("never mind");
        Assert.Equal("Okay.", rig.Last);
        Assert.Equal(2, rig.Center.PendingAlarms.Count);
    });

    [Fact]
    public void Reminders_are_quiet_when_they_should_be() => Rig.Run(async rig =>
    {
        var shown = new List<string>();
        rig.Center.NotificationRequested += (_, text) => shown.Add(text);
        foreach (var what in new[] { "one", "two", "three" }) await rig.Type($"remind me in 10 minutes to do {what}");
        var all = rig.Center.PendingAlarms.Select(a => a.Text).ToList();
        Assert.Equal(["do one", "do two", "do three"], all);
        int said = rig.Speaker.Said.Count;

        rig.Windows.DoNotDisturb = true;
        rig.Clock.Time += TimeSpan.FromMinutes(10);
        rig.Center.ClockTick();
        Assert.Equal(said, rig.Speaker.Said.Count);
        Assert.Contains("Here's your reminder: do two.", shown);

        rig.Windows.DoNotDisturb = false;
        rig.Windows.Locked = true;
        shown.Clear();
        await rig.Type("remind me in 10 minutes to buy a zebra");
        rig.Clock.Time += TimeSpan.FromMinutes(10);
        rig.Center.ClockTick();
        Assert.Equal("You have a reminder.", rig.Speaker.Said[^1]);
        Assert.Equal(["You have a reminder."], shown);
    });

    [Fact]
    public void Late_ones_are_said_after_a_restart()
    {
        Rig.Run(async rig =>
        {
            await rig.Type("remind me in 10 minutes to call Sam");
            await rig.Idle(200);
        });
        Rig.Run(async rig =>
        {
            await rig.Until(() => rig.Texts.Any(t => t.StartsWith("You had a reminder")), "The late reminder");
            Assert.Contains("You had a reminder for 2:40 PM: call Sam.", rig.Texts);
            Assert.Empty(rig.Center.PendingAlarms);
        }, rig => rig.Clock.Time += TimeSpan.FromHours(2), keepFiles: true);
    }

    // ---------- the PC ----------

    [Fact]
    public void Volume_brightness_battery_and_lock() => Rig.Run(async rig =>
    {
        await rig.Type("volume to 30 percent");
        Assert.Equal((30, false), rig.Windows.Sound);
        await rig.Type("mute");
        Assert.Equal((30, true), rig.Windows.Sound);
        await rig.Type("what's the volume");
        Assert.Equal("The sound is muted, at 30 percent.", rig.Last);
        await rig.Type("brightness down");
        Assert.Equal(45, rig.Windows.Light);
        await rig.Type("how much battery is left");
        Assert.Equal("The battery is at 80 percent, with about 1 hour and 35 minutes left.", rig.Last);
        rig.Windows.Charge = null;
        await rig.Type("battery level");
        Assert.Equal("This PC doesn't have a battery that I can see.", rig.Last);
        rig.Windows.Light = null;
        await rig.Type("brightness up");
        Assert.Equal("This screen doesn't let me change its brightness.", rig.Last);
        rig.Windows.Sound = null;
        await rig.Type("volume up");
        Assert.Equal("I don't see a speaker to control.", rig.Last);
        await rig.Type("lock my computer");
        Assert.Contains("lock", rig.Windows.Did);
    });

    [Fact]
    public void Players() => Rig.Run(async rig =>
    {
        await rig.Type("pause");
        Assert.Equal(["spotify pause"], rig.Desktop.Did);
        rig.Windows.Elsewhere = true; // a video in the browser is what's playing
        await rig.Type("pause");
        Assert.Equal(["media pause"], rig.Windows.Did);
        await rig.Type("pause spotify");
        Assert.Equal(["spotify pause", "spotify pause"], rig.Desktop.Did);
        rig.Windows.Player = null;
        await rig.Type("next video");
        Assert.Equal("Nothing is playing that I can control.", rig.Last);
    });

    [Fact]
    public void Models_use_the_same_commands() => Rig.Run(async rig =>
    {
        rig.Code.Actions.AddRange([new("timer", "10 minutes for the pasta"), new("reminder", "tomorrow at 4 pm to call Sam"), new("volume", "35"), new("timer", "whenever"), new("brightness", "20")]);
        await rig.Type("hey claude, get me ready for cooking");
        Assert.Equal([false, false, false, true, false], rig.Code.Outcomes.Select(o => o.IsError));
        Assert.Equal(["pasta", "call Sam"], rig.Center.PendingAlarms.Select(a => a.Text));
        Assert.Contains("Okay, 4 PM tomorrow: call Sam.", rig.Texts);
        Assert.Equal((35, false), rig.Windows.Sound);
        Assert.Equal(20, rig.Windows.Light);
    });

    [Fact]
    public void A_muted_microphone_is_mentioned_once_and_never_changed() => Rig.Run(async rig =>
    {
        var card = Assert.Single(rig.Center.Log, e => e.Text.StartsWith("Windows has your microphone muted."));
        Assert.True(card.AwaitingAnswer);
        var opened = new List<string>();
        var real = Processes.Starter;
        Processes.Starter = p => { opened.Add(p.FileName); return null; };
        try { rig.Center.AnswerConfirmation(yes: true); }
        finally { Processes.Starter = real; }
        Assert.Equal(["ms-settings:sound"], opened);
        Assert.False(card.AwaitingAnswer);
        Assert.Equal((70, true), rig.Windows.Mic);
        await rig.Idle();
    }, rig => rig.Windows.Mic = (70, true));
}
