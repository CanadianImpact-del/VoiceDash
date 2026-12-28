using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class LocalCoderNewClassTests
{
    [Theory]
    [InlineData("90 seconds", 90)]
    [InlineData("1 sec", 1)]
    [InlineData("5 mins", 300)]
    [InlineData("2 hrs", 7200)]
    [InlineData("a minute", 60)]
    [InlineData("an hour", 3600)]
    [InlineData("nineteen minutes", 1140)]
    [InlineData("twenty five minutes", 1500)]
    [InlineData("Twenty-five  Minutes.", 1500)]
    [InlineData("ninety nine seconds", 99)]
    [InlineData("half an hour", 1800)]
    [InlineData("half a minute", 30)]
    [InlineData("an hour and a half", 5400)]
    [InlineData("a minute and a half", 90)]
    [InlineData("two and a half hours", 9000)]
    [InlineData("2 and a half minutes", 150)]
    [InlineData("1 hour and 20 minutes", 4800)]
    [InlineData("one hour 5 minutes 10 seconds", 3910)]
    [InlineData("1 hour, 5 minutes, and 10 seconds", 3910)]
    [InlineData("24 hours", 86400)]
    public void Understands(string text, int seconds) => Assert.Equal(TimeSpan.FromSeconds(seconds), SpokenDuration.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("minutes")]
    [InlineData("five")]
    [InlineData("five minutes please")]
    [InlineData("in five minutes")]
    [InlineData("5 minutes 5 minutes")]
    [InlineData("5 seconds 1 hour")]
    [InlineData("0 minutes")]
    [InlineData("25 hours")]
    [InlineData("24 hours and 1 second")]
    [InlineData("99999999999999999999 hours")]
    [InlineData("9223372036854775807 seconds")]
    [InlineData("twenty twenty minutes")]
    [InlineData("half")]
    [InlineData("five minutes and")]
    public void Rejects(string? text) => Assert.Null(SpokenDuration.Parse(text));
}
