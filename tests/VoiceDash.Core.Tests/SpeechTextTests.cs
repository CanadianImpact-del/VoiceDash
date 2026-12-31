using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SpeechTextTests
{
    [Fact]
    public void Clean_removes_markdown() => Each(
    [
        ("**Bold** and *italic*", "Bold and italic"), ("See [the docs](https://example.com/page) now", "See the docs now"),
        ("Go to https://example.com/a/b?c=d today", "Go to a link on screen today"),
        ("Run `ipconfig` in a terminal", "Run ipconfig in a terminal")
    ], (input, expected) => Assert.Equal(expected, SpeechText.Clean(input)));

    [Fact]
    public void Code_blocks_are_not_read_aloud()
    {
        var spoken = SpeechText.Clean("Try this:\n```powershell\nGet-Process | Stop-Process\n```\nDone.");
        Assert.DoesNotContain("Get-Process", spoken);
        Assert.Contains("code shown on screen", spoken);
        Assert.EndsWith("Done.", spoken);
    }

    [Fact]
    public void Chunker_waits_for_a_space_after_the_period()
    {
        var c = new SentenceChunker();
        Assert.Empty(c.Push("Opening Spotify."));       // could still be "Spotify.exe"
        Assert.Equal(["Opening Spotify."], c.Push(" Enjoy"));
        Assert.Equal("Enjoy", c.Flush());
    }

    [Fact]
    public void Chunker_splits_on_real_sentence_ends() => Each<string, string[]>(
    [
        ("Version 3.5 is out. Update now. ", new[] { "Version 3.5 is out.", "Update now." }),
        ("Wait... really? Yes. ", new[] { "Wait...", "really?", "Yes." })
    ], (text, expected) =>
    {
        Assert.Equal(expected, new SentenceChunker().Push(text));
    });
}
