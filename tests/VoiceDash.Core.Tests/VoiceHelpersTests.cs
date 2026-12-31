using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class VoiceHelpersTests
{
    private static readonly LexiconWords Words = new(["voice", "dash", "ko", "wal", "check", "k", "ow", "al", "the", "app", "git", "hub", "cats", "it's", "sam", "s", "well", "known"]);

    [Fact]
    public void Unknown_words_are_put_together() => Each(
    [
        ("The voicedash app.", "The voice dash app."), ("GitHub, the app", "Git Hub, the app"), ("well-known", "well known")
    ], (text, known) => Assert.Equal(known, Words.Known(text)));

    [Fact]
    public void Speech_gets_longer_or_shorter_at_the_same_pitch() => Each<double>([0.8, 1.3], speed =>
    {
        const int rate = 24000;
        var tone = Enumerable.Range(0, rate * 2).Select(i => (float)Math.Sin(i * 2 * Math.PI * 200 / rate) * 0.5f).ToArray();
        var stretch = new TimeStretch(speed, rate);
        var result = new List<float>();
        for (int at = 0; at < tone.Length; at += 5000) result.AddRange(stretch.Push(tone.AsSpan(at, Math.Min(5000, tone.Length - at)))); // as it arrives
        result.AddRange(stretch.Push([], last: true));
        Assert.InRange(result.Count / (double)tone.Length, 1 / speed - 0.05, 1 / speed + 0.05);
        int crossings = Enumerable.Range(1, result.Count - 1).Count(i => result[i - 1] < 0 && result[i] >= 0);
        Assert.InRange(crossings / (result.Count / (double)rate), 195, 205);
        Assert.True(Enumerable.Range(1, result.Count - 1).Max(i => Math.Abs(result[i] - result[i - 1])) < 0.1, "a click");
    });

    [Fact]
    public void Every_voice_has_its_files()
    {
        Assert.Equal(LocalVoice.All.Length, LocalVoice.All.Select(v => v.Name).Distinct().Count());
        foreach (var voice in LocalVoice.All)
        {
            Assert.NotEmpty(voice.Files);
            Assert.All(voice.Files, f => Assert.Matches("/resolve/[0-9a-f]{40}/", f.Item.Url)); // pinned, not "main"
        }
        Assert.True(LocalVoice.All.Count(v => v.Name.Contains("relaxed") || v.Name.Contains("warm")) >= 2);
    }

    [Fact]
    public void Reads_a_wav()
    {
        var (samples, rate) = WavAudio.Read(SpeechSegmenter.ToWav([0, 16384, -16384]));
        Assert.Equal(16000, rate);
        Assert.Equal([0f, 0.5f, -0.5f], samples);
    }
}
