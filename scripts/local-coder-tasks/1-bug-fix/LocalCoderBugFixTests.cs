using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class LocalCoderBugFixTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1_000, "1K")]
    [InlineData(12_400, "12.4K")]
    [InlineData(12_960, "12.9K")]
    [InlineData(99_990, "99.9K")]
    [InlineData(124_900, "124K")]
    [InlineData(999_999, "999K")]
    [InlineData(1_000_000, "1M")]
    [InlineData(999_999_999, "999M")]
    [InlineData(2_990_000_000, "2.9B")]
    public void Counts_are_never_shown_as_more_than_they_are(long tokens, string shown) => Assert.Equal(shown, TokenText.Short(tokens));

    [Theory]
    [InlineData(4_190_000, "4.1 million")]
    [InlineData(12_960, "12 thousand")]
    public void Speech_is_unchanged(long tokens, string spoken) => Assert.Equal(spoken, TokenText.Spoken(tokens));
}
