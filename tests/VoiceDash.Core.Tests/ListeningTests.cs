using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class AddressedTests
{
    private static readonly string[] Names = ["dwayne", "claude"];

    [Theory]
    [InlineData("Dwayne, open Notepad.", "dwayne", "open Notepad.")]
    [InlineData(" Duane, what time is it?", "dwayne", "what time is it?")]
    [InlineData("Wayne, close Edge.", "dwayne", "close Edge.")]
    [InlineData("Hey Dwayne, new tab.", "dwayne", "new tab.")]
    [InlineData("Hey Claude, tell me a joke.", "claude", "tell me a joke.")]
    [InlineData("Claude, how far is the moon?", "claude", "how far is the moon?")]
    [InlineData("Okay, cloud. What's up?", "claude", "What's up?")]   // with a greeting, near misses count
    [InlineData("- Dwayne, what time is it?", "dwayne", "what time is it?")] // Whisper sometimes starts with a dash
    public void Addressed(string heard, string name, string rest)
    {
        Assert.True(Transcript.TryAddressed(heard, Names, out var who, out var what));
        Assert.Equal(name, who);
        Assert.Equal(rest, what);
    }

    [Theory]
    [InlineData("Dwayne.")]
    [InlineData("Hey, Claude.")]
    [InlineData("Dwayne. Thank you.")] // a phantom after the name is nothing
    public void Name_alone_opens_a_listening_window(string heard)
    {
        Assert.True(Transcript.TryAddressed(heard, Names, out _, out var rest));
        Assert.Null(rest);
    }

    [Theory]
    [InlineData("Cloud computing is the future.")]   // not "hey cloud", and "cloud" isn't close enough alone
    [InlineData("I told Dwayne about it.")]           // the name isn't first
    [InlineData("What time is it?")]
    [InlineData("Draw me a cat.")]
    [InlineData("[BLANK_AUDIO]")]
    [InlineData("")]
    public void Not_addressed(string heard) => Assert.False(Transcript.TryAddressed(heard, Names, out _, out _));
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
    public void Short_pauses_inside_a_sentence_dont_end_it()
    {
        var s = new SpeechSegmenter(pauseMs: 800);
        var speech = Run(0.9f, 20).Concat(Run(0.1f, 15)).Concat(Run(0.9f, 20)).Concat(Run(0.1f, 30)); // 480 ms gap
        var events = Feed(s, speech);
        Assert.Equal(2, events.Count);
        Assert.Equal(SegmentEvent.Started, events[0].Item2);
        Assert.Equal(SegmentEvent.Ended, events[1].Item2);
    }

    [Fact]
    public void A_click_is_too_short_to_be_a_phrase()
    {
        var s = new SpeechSegmenter(minSpeechMs: 160); // 5 frames
        var events = Feed(s, Run(0.05f, 10).Concat(Run(0.9f, 3)).Concat(Run(0.05f, 40)));
        Assert.Equal([(11, SegmentEvent.Started)], events); // started, but never reported as ended
        Assert.False(s.InSpeech);
        Assert.Empty(s.LastPhrase);
    }

    [Fact]
    public void Endless_speech_is_cut_at_the_limit()
    {
        var s = new SpeechSegmenter(maxPhraseMs: 3200); // 100 frames
        var events = Feed(s, Run(0.9f, 250));
        Assert.Contains(events, e => e.Item2 == SegmentEvent.Ended);
        Assert.True(s.LastPhrase.Length <= 100 * SpeechSegmenter.FrameSamples);
    }

    [Fact]
    public void Current_shows_the_phrase_so_far()
    {
        var s = new SpeechSegmenter();
        Feed(s, Run(0.9f, 30));
        Assert.True(s.InSpeech);
        Assert.Equal(30 * SpeechSegmenter.FrameSamples, s.Current().Length);
    }

    [Fact]
    public void Reset_forgets_a_phrase_in_progress()
    {
        var s = new SpeechSegmenter();
        Feed(s, Run(0.9f, 30));
        s.Reset();
        Assert.False(s.InSpeech);
        Assert.Empty(Feed(s, Run(0.05f, 50)));
    }

    [Fact]
    public void Wav_wrapping_round_trips_through_the_whisper_converter()
    {
        var samples = Enumerable.Range(0, 32000).Select(i => (short)(i % 2000)).ToArray();
        var wav = SpeechSegmenter.ToWav(samples);
        Assert.Equal(wav, WavAudio.ToWhisperFormat(wav)); // already 16 kHz mono 16-bit, 2 s: unchanged
    }

    [Fact]
    public void Frames_must_be_the_right_size() =>
        Assert.Throws<ArgumentException>(() => new SpeechSegmenter().Push(new short[100], 0.9f));
}
