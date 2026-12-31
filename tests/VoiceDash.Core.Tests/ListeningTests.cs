using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class AddressedTests
{
    private static readonly string[] Names = ["dwayne", "claude"];

    [Fact]
    public void Addressed() => Each(
    [
        ("Dwayne, open Notepad.", "dwayne", "open Notepad."), (" Duane, what time is it?", "dwayne", "what time is it?"),
        ("Claude, how far is the moon?", "claude", "how far is the moon?")
    ], (heard, name, rest) =>
    {
        Assert.True(Transcript.TryAddressed(heard, Names, out var who, out var what));
        Assert.Equal(name, who);
        Assert.Equal(rest, what);
    });

    [Fact]
    public void Name_alone_opens_a_listening_window() => Each(
    [
        "Dwayne.",
        "Dwayne. Thank you." // a phantom after the name is nothing
    ], heard =>
    {
        Assert.True(Transcript.TryAddressed(heard, Names, out _, out var rest));
        Assert.Null(rest);
    });

    [Fact]
    public void Not_addressed() => Each(
    [
        "Cloud computing is the future.", // not "hey cloud", and "cloud" isn't close enough alone
        "I told Dwayne about it.", // the name isn't first
        "[BLANK_AUDIO]"
    ], heard => Assert.False(Transcript.TryAddressed(heard, Names, out _, out _)));
}

public class SpeechSegmenterTests
{
    private static short[] Frame(short value = 100) => Enumerable.Repeat(value, SpeechSegmenter.FrameSamples).ToArray();

    /// <summary>Feeds probabilities, one frame each; returns the events that weren't None, with their frame index.</summary>
    private static List<(int, SegmentEvent)> Feed(SpeechSegmenter s, IEnumerable<float> probabilities)
    {
        var events = new List<(int, SegmentEvent)>();
        int i = 0;
        foreach (var p in probabilities)
        {
            var e = s.Push(Frame((short)(i + 1)), p);
            if (e != SegmentEvent.None) events.Add((i, e));
            i++;
        }
        return events;
    }

    private static IEnumerable<float> Run(float p, int frames) => Enumerable.Repeat(p, frames);

    [Fact]
    public void Silence_is_never_a_phrase()
    {
        var s = new SpeechSegmenter();
        Assert.Empty(Feed(s, Run(0.05f, 200)));
        Assert.False(s.InSpeech);
    }

    [Fact]
    public void A_phrase_starts_on_speech_and_ends_after_the_pause()
    {
        var s = new SpeechSegmenter(pauseMs: 800); // 25 frames
        var events = Feed(s, Run(0.05f, 20).Concat(Run(0.9f, 40)).Concat(Run(0.05f, 30)));
        Assert.Equal([(21, SegmentEvent.Started), (84, SegmentEvent.Ended)], events);
        // Pre-roll (10 frames) + start frames + speech + a short tail; most of the pause is trimmed.
        int frames = s.LastPhrase.Length / SpeechSegmenter.FrameSamples;
        Assert.InRange(frames, 50, 60);
        Assert.Equal(11, s.LastPhrase[0]); // starts 10 frames before speech began (frame index 10 holds value 11)
    }

    [Fact]
    public void Endless_speech_is_cut_at_the_limit()
    {
        var s = new SpeechSegmenter(maxPhraseMs: 3200); // 100 frames
        var events = Feed(s, Run(0.9f, 250));
        Assert.Contains(events, e => e.Item2 == SegmentEvent.Ended);
        Assert.True(s.LastPhrase.Length <= 100 * SpeechSegmenter.FrameSamples);
    }
}
