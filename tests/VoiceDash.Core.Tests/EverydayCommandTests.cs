using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class EverydayCommandTests
{
    private static readonly CommandParser Parser = new("dwayne");
    private static VoiceCommand One(string text) => Assert.Single(Parser.ParseAll(text));

    [Theory]
    [InlineData("volume up", "up", null)]
    [InlineData("Dwayne, turn it up.", "up", null)]
    [InlineData("turn the volume up a bit", "up", null)]
    [InlineData("turn down the volume", "down", null)]
    [InlineData("turn the music down", "down", null)]
    [InlineData("quieter", "down", null)]
    [InlineData("Dwayne, set the volume to 40 percent.", "set", "40")]
    [InlineData("volume 40%", "set", "40")]
    [InlineData("volume to thirty five", "set", "35")]
    [InlineData("turn the volume down to 20", "set", "20")]
    [InlineData("volume to max", "set", "100")]
    [InlineData("mute", "mute", null)]
    [InlineData("mute the sound", "mute", null)]
    [InlineData("unmute", "unmute", null)]
    [InlineData("what's the volume", "level", null)]
    public void Volume(string text, string what, string? percent) => Assert.Equal(new VoiceCommand(CommandKind.Volume, what, percent), One(text));

    [Theory]
    [InlineData("pause the video", "pause")]
    [InlineData("stop the podcast", "pause")]
    [InlineData("resume the video", "play")]
    [InlineData("play the video", "play")]
    [InlineData("next video", "next")]
    [InlineData("skip this episode", "next")]
    [InlineData("previous episode", "previous")]
    public void Players(string text, string action) => Assert.Equal(new VoiceCommand(CommandKind.Media, action), One(text));

    [Theory]
    [InlineData("brightness up", "up", null)]
    [InlineData("dim the screen", "down", null)]
    [InlineData("make the screen brighter", "up", null)]
    [InlineData("set the brightness to fifty percent", "set", "50")]
    public void Brightness(string text, string what, string? percent) => Assert.Equal(new VoiceCommand(CommandKind.Brightness, what, percent), One(text));

    [Theory]
    [InlineData("battery level", CommandKind.Battery)]
    [InlineData("how much battery is left", CommandKind.Battery)]
    [InlineData("how much battery do I have left?", CommandKind.Battery)]
    [InlineData("what's my battery", CommandKind.Battery)]
    [InlineData("lock my computer", CommandKind.LockPc)]
    [InlineData("Dwayne, lock the PC.", CommandKind.LockPc)]
    public void Battery_and_lock(string text, CommandKind kind) => Assert.Equal(kind, One(text).Kind);

    [Theory]
    [InlineData("set a timer for 10 minutes", "600", null)]
    [InlineData("Dwayne, set a timer for ten minutes.", "600", null)]
    [InlineData("ten minute timer", "600", null)]
    [InlineData("start a 5 minute timer", "300", null)]
    [InlineData("set a pasta timer for 12 minutes", "720", "pasta")]
    [InlineData("set a 12 minute pasta timer", "720", "pasta")]
    [InlineData("set a timer for 12 minutes for the pasta", "720", "pasta")]
    [InlineData("set a timer called laundry for an hour", "3600", "laundry")]
    [InlineData("set a timer for 1 hour and 20 minutes", "4800", null)]
    [InlineData("set a timer for two minutes and thirty seconds", "150", null)]
    [InlineData("set another timer for an hour and a half", "5400", null)]
    [InlineData("set a timer", null, null)]
    [InlineData("start a pasta timer", null, "pasta")]
    public void Starting_a_timer(string text, string? seconds, string? name) =>
        Assert.Equal(new VoiceCommand(CommandKind.Timer, "start", seconds, Detail: name), One(text));

    [Theory]
    [InlineData("how long is left", "left", null)]
    [InlineData("how much time is left on the timer", "left", null)]
    [InlineData("how long is left on the pasta timer", "left", "pasta")]
    [InlineData("list my timers", "left", null)]
    [InlineData("cancel the timer", "cancel", null)]
    [InlineData("stop the pasta timer", "cancel", "pasta")]
    [InlineData("cancel all timers", "cancel all", null)]
    [InlineData("cancel my timers", "cancel all", null)]
    public void Other_timer_commands(string text, string what, string? name) => Assert.Equal(new VoiceCommand(CommandKind.Timer, what, name), One(text));

    [Theory]
    [InlineData("Dwayne, remind me at 4 to call Sam.", "at 4", "call Sam")]
    [InlineData("remind me to call Sam at 4", "at 4", "call Sam")]
    [InlineData("remind me in 20 minutes to check the oven", "in 20 minutes", "check the oven")]
    [InlineData("remind me in 20 minutes", "in 20 minutes", null)]
    [InlineData("remind me to buy milk and eggs tomorrow at 5 pm", "tomorrow at 5 pm", "buy milk and eggs")]
    [InlineData("remind me tomorrow morning about the dentist", "tomorrow morning", "the dentist")]
    [InlineData("set a reminder for friday at noon to pay rent", null, null)]
    [InlineData("remind me to water the plants", null, "water the plants")]
    [InlineData("remind me", null, null)]
    [InlineData("remind me to talk to Ann at the office at 3 pm", "at 3 pm", "talk to Ann at the office")]
    public void Reminders(string text, string? when, string? what)
    {
        var c = One(text);
        Assert.Equal((CommandKind.Reminder, "add"), (c.Kind, c.Target));
        if (text.StartsWith("set a reminder")) (when, what) = ("friday at noon", "pay rent");
        Assert.Equal(when, c.Detail?.Replace("for ", ""));
        Assert.Equal(what, c.Text);
    }

    [Theory]
    [InlineData("what are my reminders", "list", null)]
    [InlineData("list my reminders", "list", null)]
    [InlineData("cancel the reminder about Sam", "cancel", "sam")]
    [InlineData("delete all reminders", "cancel all", null)]
    public void Other_reminder_commands(string text, string what, string? about) => Assert.Equal(new VoiceCommand(CommandKind.Reminder, what, about), One(text));

    /// <summary>Words these share with older commands, and with things people simply ask.</summary>
    [Theory]
    [InlineData("pause", CommandKind.Spotify)]
    [InlineData("pause the music", CommandKind.Spotify)]
    [InlineData("next song", CommandKind.Spotify)]
    [InlineData("stop", CommandKind.Deny)]
    [InlineData("stop spotify", CommandKind.Close)]
    [InlineData("next tab", CommandKind.SwitchTab)]
    [InlineData("what time is it", CommandKind.Time)]
    [InlineData("how loud is a jet engine", CommandKind.AskClaude)]
    [InlineData("what's the volume of a sphere", CommandKind.AskClaude)]
    [InlineData("how do timers work", CommandKind.AskClaude)]
    [InlineData("how long is a marathon", CommandKind.AskClaude)]
    [InlineData("what is a reminder letter", CommandKind.AskClaude)]
    [InlineData("search for egg timer", CommandKind.Search)]
    [InlineData("type set a timer for ten minutes", CommandKind.TypeText)]
    [InlineData("scroll down", CommandKind.Scroll)]
    [InlineData("play cats on youtube", CommandKind.AskClaude)]
    public void Overlaps(string text, CommandKind kind) => Assert.Equal(kind, One(text).Kind);

    [Fact]
    public void Works_next_to_other_commands() =>
        Assert.Equal([CommandKind.Volume, CommandKind.Launch], Parser.ParseAll("turn the volume down and open notepad").Select(c => c.Kind));

    [Theory]
    [InlineData("timer", "10 minutes")]
    [InlineData("reminder", "tomorrow at 4 pm to call Sam")]
    [InlineData("volume", "40")]
    [InlineData("volume", "forty percent")]
    [InlineData("brightness", "up")]
    [InlineData("media", "pause")]
    [InlineData("battery", "")]
    [InlineData("lock_pc", "")]
    public void Models_can_ask_for_them(string tool, string target) => Assert.True(ToolRegistry.Check(new ActionTag(tool, target)).Ok);

    [Theory]
    [InlineData("volume", "louder please")]
    [InlineData("volume", "140")]
    [InlineData("brightness", "mute")]
    [InlineData("media", "explode")]
    [InlineData("timer", "")]
    public void Nonsense_from_models_is_refused(string tool, string target) => Assert.False(ToolRegistry.Check(new ActionTag(tool, target)).Ok);
}

public class FollowUpTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Theory]
    [InlineData("What about tomorrow?", FollowUpKind.Accept)]
    [InlineData("And why is that?", FollowUpKind.Accept)]
    [InlineData("How far away is it", FollowUpKind.Accept)]
    [InlineData("what time is it", FollowUpKind.Accept)]
    [InlineData("pause the music", FollowUpKind.Accept)]
    [InlineData("volume down", FollowUpKind.Accept)]
    [InlineData("mute", FollowUpKind.Accept)]
    [InlineData("how long is left", FollowUpKind.Accept)]
    [InlineData("stop", FollowUpKind.Close)]
    [InlineData("That's all.", FollowUpKind.Close)]
    [InlineData("open notepad", FollowUpKind.NeedsName)]
    [InlineData("close spotify", FollowUpKind.NeedsName)]
    [InlineData("volume up", FollowUpKind.NeedsName)]
    [InlineData("type hello", FollowUpKind.NeedsName)]
    [InlineData("set a timer for 10 minutes", FollowUpKind.NeedsName)]
    [InlineData("lock the computer", FollowUpKind.NeedsName)]
    [InlineData("approve the plan", FollowUpKind.NeedsName)]
    [InlineData("update yourself", FollowUpKind.NeedsName)]
    [InlineData("what time is it and open notepad", FollowUpKind.NeedsName)]
    [InlineData("Thank you.", FollowUpKind.Ignore)]
    [InlineData("Yeah.", FollowUpKind.Ignore)]
    [InlineData("yes", FollowUpKind.Ignore)] // there's nothing to say yes to
    [InlineData("So.", FollowUpKind.Ignore)]
    [InlineData("I told her about it yesterday.", FollowUpKind.Ignore)]
    [InlineData("The dog needs to go out", FollowUpKind.Ignore)]
    [InlineData("what", FollowUpKind.Ignore)]
    [InlineData("open the door for him would you he's got his hands full", FollowUpKind.Ignore)]
    public void What_counts(string heard, FollowUpKind kind) => Assert.Equal(kind, FollowUp.Judge(heard, Parser));

    [Fact]
    public void Default_depends_on_the_profile()
    {
        Assert.True(FollowUp.IsOn(null, PolicyProfile.Developer));
        Assert.False(FollowUp.IsOn(null, PolicyProfile.Restricted));
        Assert.False(FollowUp.IsOn(false, PolicyProfile.Developer));
        Assert.True(FollowUp.IsOn(true, PolicyProfile.Restricted));
    }

    /// <summary>Every kind of action, so a new one can't slip through.</summary>
    [Fact]
    public void The_policy_refuses_everything_else()
    {
        foreach (var action in Enum.GetValues<PolicyAction>())
        {
            var result = ActionPolicy.Decide(new PolicyRequest(action, Asking.By(CommandSource.Claude, followUp: true)));
            if (action is PolicyAction.Inform or PolicyAction.AskClaude) Assert.Equal(PolicyDecision.Allow, result.Decision);
            else Assert.Equal(PolicyDecision.Block, result.Decision);
        }
    }

    [Fact]
    public void The_wake_word_still_does_everything()
    {
        var state = new HearingState("dwayne", true, false, false, "", FollowUp: true);
        Assert.Equal("Dwayne, open Notepad.", Hearing.Route("Dwayne, open Notepad.", state, Parser).Send);
        Assert.False(Hearing.Route("Dwayne, open Notepad.", state, Parser).FollowUp);
        Assert.True(Hearing.Route("What about tomorrow?", state, Parser).FollowUp);
        Assert.Null(Hearing.Route("open notepad", state, Parser).Send);
        Assert.Null(Hearing.Route("What about tomorrow?", state with { FollowUp = false }, Parser).Send);
    }
}

public class QuietSpeechTests
{
    private static byte[] Tone(double decibels, int seconds = 1, int silence = 0)
    {
        var samples = new short[16000 * seconds + silence];
        double peak = Math.Pow(10, decibels / 20) * Math.Sqrt(2) * 32768;
        for (int i = 0; i < 16000 * seconds; i++) samples[i] = (short)Math.Round(peak * Math.Sin(i * 0.2));
        return SpeechSegmenter.ToWav(samples);
    }

    private static double Level(byte[] wav) => WavAudio.SpeechLevel(wav.AsSpan(44));

    [Fact]
    public void Level_of_speech()
    {
        foreach (var level in new[] { -20.0, -40, -55 }) Assert.InRange(Level(Tone(level)), level - 1, level + 1);
        Assert.InRange(Level(Tone(-40, silence: 16000 * 4 / 10)), -41, -39); // pauses don't count
        Assert.Equal(double.NegativeInfinity, WavAudio.SpeechLevel([]));
    }

    [Fact]
    public void Says_once_that_the_microphone_is_quiet()
    {
        var mic = new QuietMicrophone();
        Assert.False(mic.Heard(-50)); Assert.False(mic.Heard(-50)); Assert.False(mic.Heard(-25)); // one normal phrase starts over
        Assert.False(mic.Heard(-50)); Assert.False(mic.Heard(-50)); Assert.False(mic.Heard(-50));
        Assert.True(mic.Heard(-50));
        Assert.False(mic.Heard(-50));
        Assert.False(mic.Input((0, true)));
        Assert.True(new QuietMicrophone().Input((80, true)));
        Assert.True(new QuietMicrophone().Input((5, false)));
        Assert.False(new QuietMicrophone().Input((60, false)));
        Assert.False(new QuietMicrophone().Input(null));
    }
}
