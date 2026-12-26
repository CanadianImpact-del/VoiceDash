using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TextNormalizerTests
{
    [Theory]
    [InlineData("  Open   SPOTIFY!! ", "open spotify")]
    [InlineData("Notepad++", "notepad++")]
    [InlineData("C#", "c#")]
    [InlineData("Don’t", "don't")]
    [InlineData("'quoted'", "quoted")]
    [InlineData("tab\tand\nnewline", "tab and newline")]
    [InlineData("Café", "café")]
    [InlineData("...", "")]
    [InlineData(null, "")]
    public void Normalize(string? input, string expected) =>
        Assert.Equal(expected, TextNormalizer.Normalize(input));

    [Fact]
    public void Compact_removes_spaces() =>
        Assert.Equal("vscode", TextNormalizer.Compact("VS  Code"));
}
