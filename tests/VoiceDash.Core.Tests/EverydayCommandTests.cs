using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class EverydayCommandTests
{
    private static readonly CommandParser Parser = new("dwayne");
    private static VoiceCommand One(string text) => Assert.Single(Parser.ParseAll(text));

    [Fact]
    public void Volume() => Each<string, string, string?>(
    [
        ("Dwayne, turn it up.", "up", null), ("quieter", "down", null), ("volume to thirty five", "set", "35"), ("mute", "mute", null),
        ("what's the volume", "level", null)
    ], (text, what, percent) => Assert.Equal(new VoiceCommand(CommandKind.Volume, what, percent), One(text)));

    [Fact]
    public void Players() => Each([("pause the video", "pause"), ("skip this episode", "next")], (text, action) =>
        Assert.Equal(new VoiceCommand(CommandKind.Media, action), One(text)));

    [Fact]
    public void Brightness() => Each<string, string, string?>(
    [
        ("dim the screen", "down", null), ("set the brightness to fifty percent", "set", "50")
    ], (text, what, percent) => Assert.Equal(new VoiceCommand(CommandKind.Brightness, what, percent), One(text)));

    [Fact]
    public void Battery_and_lock() => Each(
    [
        ("how much battery is left", CommandKind.Battery), ("Dwayne, lock the PC.", CommandKind.LockPc)
    ], (text, kind) => Assert.Equal(kind, One(text).Kind));

    [Fact]
    public void Starting_a_timer() => Each<string, string?, string?>(
    [
        ("Dwayne, set a timer for ten minutes.", "600", null), ("set a pasta timer for 12 minutes", "720", "pasta"),
        ("set a timer for two minutes and thirty seconds", "150", null), ("set a timer", null, null)
    ], (text, seconds, name) => Assert.Equal(new VoiceCommand(CommandKind.Timer, "start", seconds, Detail: name), One(text)));

    [Fact]
    public void Other_timer_commands() => Each<string, string, string?>(
    [
        ("how long is left on the pasta timer", "left", "pasta"), ("stop the pasta timer", "cancel", "pasta"),
        ("cancel all timers", "cancel all", null)
    ], (text, what, name) => Assert.Equal(new VoiceCommand(CommandKind.Timer, what, name), One(text)));

    [Fact]
    public void Reminders() => Each<string, string?, string?>(
    [
        ("Dwayne, remind me at 4 to call Sam.", "at 4", "call Sam"),
        ("remind me to buy milk and eggs tomorrow at 5 pm", "tomorrow at 5 pm", "buy milk and eggs"),
        ("remind me to water the plants", null, "water the plants"),
        ("Dwayne, remind me a week from now about the dentist", "a week from now", "the dentist"),
        ("remind me to buy a cake a week from now", "a week from now", "buy a cake"),
        ("remind me about the dentist January 8th at 3 pm", "January 8th at 3 pm", "the dentist"),
        ("remind me that I may be late", null, "I may be late"),
        ("can you make reminders?", null, null)
    ], (text, when, what) =>
    {
        var c = One(text);
        Assert.Equal((CommandKind.Reminder, "add"), (c.Kind, c.Target));
        if (text.StartsWith("set a reminder")) (when, what) = ("friday at noon", "pay rent");
        Assert.Equal(when, c.Detail?.Replace("for ", ""));
        Assert.Equal(what, c.Text);
    });

    [Fact]
    public void Other_reminder_commands() => Each<string, string, string?>(
    [
        ("what are my reminders", "list", null), ("cancel the reminder about Sam", "cancel", "sam")
    ], (text, what, about) => Assert.Equal(new VoiceCommand(CommandKind.Reminder, what, about), One(text)));

    /// <summary>Words these share with older commands, and with things people simply ask.</summary>
    [Fact]
    public void Overlaps() => Each(
    [
        ("pause the music", CommandKind.Spotify), ("stop", CommandKind.Deny), ("stop spotify", CommandKind.Close),
        ("what's the volume of a sphere", CommandKind.AskClaude), ("type set a timer for ten minutes", CommandKind.TypeText)
    ], (text, kind) => Assert.Equal(kind, One(text).Kind));

    [Fact]
    public void Models_can_ask_for_them() => Each([("timer", "10 minutes"), ("volume", "forty percent")], (tool, target) =>
        Assert.True(ToolRegistry.Check(new ActionTag(tool, target)).Ok));

    [Fact]
    public void Nonsense_from_models_is_refused() => Each([("volume", "louder please"), ("volume", "140"), ("media", "explode")], (tool, target) =>
        Assert.False(ToolRegistry.Check(new ActionTag(tool, target)).Ok));
}

public class FollowUpTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void What_counts() => Each(
    [
        ("What about tomorrow?", FollowUpKind.Accept), ("what time is it", FollowUpKind.Accept), ("stop", FollowUpKind.Close),
        ("open notepad", FollowUpKind.NeedsName), ("volume up", FollowUpKind.NeedsName), ("type hello", FollowUpKind.NeedsName),
        ("lock the computer", FollowUpKind.NeedsName), ("what time is it and open notepad", FollowUpKind.NeedsName),
        ("Thank you.", FollowUpKind.Ignore), ("I told her about it yesterday.", FollowUpKind.Ignore)
    ], (heard, kind) => Assert.Equal(kind, FollowUp.Judge(heard, Parser)));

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
