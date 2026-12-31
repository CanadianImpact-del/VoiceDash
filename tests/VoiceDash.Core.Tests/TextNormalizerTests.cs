using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TextNormalizerTests
{
    [Fact]
    public void Normalize() => Each(
    [
        ("  Open   SPOTIFY!! ", "open spotify"), ("Notepad++", "notepad++"), ("Don’t", "don't"), ("Café", "café")
    ], (input, expected) => Assert.Equal(expected, TextNormalizer.Normalize(input)));
}
