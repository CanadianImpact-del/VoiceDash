using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SpeechTextTests
{
    [Theory]
    [InlineData("**Bold** and *italic*", "Bold and italic")]
    [InlineData("## Steps\n- Open Settings\n- Click Display", "Steps Open Settings Click Display")]
    [InlineData("1. First\n2) Second", "First Second")]
    [InlineData("See [the docs](https://example.com/page) now", "See the docs now")]
    [InlineData("Go to https://example.com/a/b?c=d today", "Go to a link on screen today")]
    [InlineData("Run `ipconfig` in a terminal", "Run ipconfig in a terminal")]
    [InlineData("> quoted line", "quoted line")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Clean_removes_markdown(string? input, string expected) =>
        Assert.Equal(expected, SpeechText.Clean(input));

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
    public void Chunker_handles_tokens_split_mid_word()
    {
        var c = new SentenceChunker();
        var all = new List<string>();
        foreach (var piece in new[] { "Hel", "lo the", "re! How ", "are you", "? Fine" })
            all.AddRange(c.Push(piece));
        Assert.Equal(["Hello there!", "How are you?"], all);
        Assert.Equal("Fine", c.Flush());
    }

    [Theory]
    [InlineData("Version 3.5 is out. Update now. ", new[] { "Version 3.5 is out.", "Update now." })]
    [InlineData("Use an editor, e.g. Notepad. Then save. ", new[] { "Use an editor, e.g. Notepad.", "Then save." })]
    [InlineData("Wait... really? Yes. ", new[] { "Wait...", "really?", "Yes." })]
    [InlineData("Line one\nLine two\n", new[] { "Line one", "Line two" })]
    [InlineData("\n\n\n", new string[0])]
    public void Chunker_splits_on_real_sentence_ends(string text, string[] expected)
    {
        Assert.Equal(expected, new SentenceChunker().Push(text));
    }

    [Fact]
    public void Flush_on_empty_returns_null_and_clears()
    {
        var c = new SentenceChunker();
        Assert.Null(c.Flush());
        c.Push("partial");
        Assert.Equal("partial", c.Flush());
        Assert.Null(c.Flush());
    }

    [Fact]
    public void Null_or_empty_push_is_harmless()
    {
        var c = new SentenceChunker();
        Assert.Empty(c.Push(null));
        Assert.Empty(c.Push(""));
    }
}
