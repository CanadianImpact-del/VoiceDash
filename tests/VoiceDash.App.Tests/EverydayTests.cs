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
        Assert.False(rig.Center.FollowUp.Open); // not before the voice has stopped
        await rig.Spoken();
        Assert.True(rig.Center.FollowUp.Open);
        Assert.Equal(8, rig.Center.FollowUp.Seconds);
        Assert.True(rig.Center.Listening.MicLive);

        await rig.Say("And what about at sunset?");
        Assert.Equal(2, rig.Code.Asked.Count);
        await rig.Until(() => rig.Speaker.IsSpeaking, "the second answer");
        Assert.False(rig.Center.FollowUp.Open);
        await rig.Spoken();
        Assert.True(rig.Center.FollowUp.Open); // the answer opens it again
    }, rig => rig.Speaker.Lifelike = true);

    [Theory]
    [InlineData("open notepad")]
    [InlineData("type hello")]
    [InlineData("press enter")]
    [InlineData("update yourself")]
    [InlineData("what time is it and open notepad")]
    public void Nothing_that_acts_works_without_it(string words) => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, what time is it?");
        await rig.Spoken();
        await rig.Say(words);
        Assert.Empty(rig.Actions);
        Assert.Empty(rig.Center.Timers.Pending);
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
        Assert.True(rig.Center.FollowUp.Open);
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
        Assert.Empty(rig.Center.Timers.Pending);

        rig.Code.Outcomes.Clear();
        await rig.Say("Dwayne, tell me a story"); // with the name everything works again
        await rig.Until(() => rig.Code.Outcomes.Count == 6, "all of it again");
        Assert.All(rig.Code.Outcomes, o => Assert.False(o.IsError, o.Result));
    });

    [Fact]
    public void Off_in_restricted_and_when_turned_off() => Rig.Run(async rig =>
    {
        async Task Never()
        {
            rig.Center.ApplySettings();
            await rig.Say("Dwayne, what time is it?");
            await rig.Spoken();
            Assert.False(rig.Center.FollowUp.Open);
        }
        rig.Settings.FollowUp = false;
        await Never();
        rig.Settings.FollowUp = null;
        rig.Settings.Profile = "restricted";
        await Never();
        rig.Settings.FollowUp = true;
        rig.Policy.Values[PolicyRules.AllowWakeWord] = 0; // an organization that doesn't want an open microphone
        rig.Center.ApplySettings();
        rig.Center.Listening.PushToTalk();
        await rig.Say("what time is it");
        await rig.Spoken();
        Assert.False(rig.Center.FollowUp.Open);
    });
}

public class LogLinesTests
{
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
        Assert.False(rig.Center.FollowUp.Open);

        await rig.Type("cancel the timer");
        Assert.Equal("Cancelled the 1 hour timer.", rig.Last);
        Assert.Empty(rig.Center.Timers.Pending);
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
            Assert.Empty(rig.Center.Timers.Pending);
        }, rig => rig.Clock.Time += TimeSpan.FromHours(2), keepFiles: true);
    }

    [Fact]
    public void An_early_reminder_comes_first_and_then_the_real_one() => Rig.Run(async rig =>
    {
        var shown = new List<string>();
        rig.Center.NotificationRequested += (title, text) => shown.Add($"{title}: {text}");
        await rig.Say("Dwayne, remind me a week from now about the dentist");
        Assert.EndsWith(": the dentist. When should I remind you beforehand?", rig.Last);
        Assert.Single(rig.Center.Timers.Pending); // kept before anything is answered
        await rig.Spoken();
        await rig.Say("The day before."); // an answer needs no wake word
        Assert.StartsWith("Okay, also at ", rig.Last);
        await rig.Type("what are my reminders");
        Assert.StartsWith("You have one reminder: ", rig.Last);

        rig.Clock.Time += TimeSpan.FromDays(6);
        rig.Center.ClockTick();
        rig.Center.ClockTick();
        Assert.StartsWith("Reminder: Early reminder: the dentist, ", Assert.Single(shown));
        rig.Clock.Time += TimeSpan.FromDays(1);
        rig.Center.ClockTick();
        rig.Center.ClockTick();
        Assert.Equal("Reminder: Here's your reminder: the dentist.", shown[1]);
        Assert.Equal(2, shown.Count);
        Assert.Empty(rig.Center.Timers.Pending);
    });

    [Fact]
    public void Without_an_early_one_the_reminder_still_comes() => Rig.Run(async rig =>
    {
        await rig.Type("remind me a week from now about the dentist");
        await rig.Type("no");
        Assert.Equal("Okay.", rig.Last);
        await rig.Type("remind me 3 days from now to pay rent");
        await rig.Type("a week before");
        Assert.StartsWith("That's already passed, so I'll only remind you at ", rig.Last);
        await rig.Type("remind me 4 days from now to water the plants");
        await rig.Type("mute"); // no answer
        Assert.Equal(3, rig.Center.Timers.Pending.Count);
    });

    // ---------- the PC ----------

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
