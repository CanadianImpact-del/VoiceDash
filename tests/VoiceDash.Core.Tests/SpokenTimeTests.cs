using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SpokenTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 30, 0, TimeSpan.Zero); // a Wednesday

    private static string? At(string text, DateTimeOffset? now = null, TimeZoneInfo? zone = null) => SpokenTime.Moment(text, now ?? Now, zone ?? TimeZoneInfo.Utc) is not { } w ? null
        : w.At.ToString("MM-dd HH:mm") + (w.Other is { } o ? " or " + o.ToString("MM-dd HH:mm") : "");

    [Theory]
    [InlineData("10 minutes", 600)]
    [InlineData("ten minutes", 600)]
    [InlineData("twenty five minutes", 1500)]
    [InlineData("an hour", 3600)]
    [InlineData("an hour and a half", 5400)]
    [InlineData("one and a half hours", 5400)]
    [InlineData("half an hour", 1800)]
    [InlineData("a quarter of an hour", 900)]
    [InlineData("1 hour and 20 minutes", 4800)]
    [InlineData("one hour twenty minutes", 4800)]
    [InlineData("90 seconds", 90)]
    [InlineData("two minutes and thirty seconds", 150)]
    [InlineData("a hundred and twenty minutes", 7200)]
    [InlineData("a couple of minutes", 120)]
    [InlineData("1.5 hours", 5400)]
    [InlineData("two days", 172800)]
    public void Lengths(string text, int seconds) => Assert.Equal(TimeSpan.FromSeconds(seconds), SpokenTime.Duration(text));

    [Theory]
    [InlineData("")]
    [InlineData("ten")]
    [InlineData("minutes")]
    [InlineData("zero minutes")]
    [InlineData("ten minutes of fame")]
    [InlineData("the pasta")]
    [InlineData("9999 weeks")]
    public void Not_lengths(string text) => Assert.Null(SpokenTime.Duration(text));

    [Theory]
    [InlineData("in 20 minutes", "12-23 14:50")]
    [InlineData("in an hour and a half", "12-23 16:00")]
    [InlineData("in two days", "12-25 14:30")]
    [InlineData("at 4", "12-23 16:00")]                     // nobody means four in the morning
    [InlineData("at four thirty", "12-23 16:30")]
    [InlineData("at 4 pm", "12-23 16:00")]
    [InlineData("at 4 p.m.", "12-23 16:00")]
    [InlineData("at 4:15pm", "12-23 16:15")]
    [InlineData("at 4 am", "12-24 04:00")]
    [InlineData("at 2", "12-24 14:00")]                     // today's has passed
    [InlineData("at 16:45", "12-23 16:45")]
    [InlineData("at half past three", "12-23 15:30")]
    [InlineData("at quarter to four", "12-23 15:45")]
    [InlineData("at ten past five", "12-23 17:10")]
    [InlineData("at noon", "12-24 12:00")]
    [InlineData("at midnight", "12-24 00:00")]
    [InlineData("tomorrow at 9 am", "12-24 09:00")]
    [InlineData("tomorrow morning", "12-24 09:00")]
    [InlineData("tomorrow morning at 7", "12-24 07:00")]
    [InlineData("at 7 tomorrow morning", "12-24 07:00")]
    [InlineData("at 7 in the evening", "12-23 19:00")]
    [InlineData("tonight at 8", "12-23 20:00")]
    [InlineData("tonight", "12-23 20:00")]
    [InlineData("on friday at noon", "12-25 12:00")]
    [InlineData("friday morning", "12-25 09:00")]
    [InlineData("wednesday at 5 pm", "12-30 17:00")]         // said on a Wednesday: the next one
    [InlineData("the day after tomorrow at 1", "12-25 13:00")]
    [InlineData("at five oh five", "12-23 17:05")]
    [InlineData("at 730 pm", "12-23 19:30")]
    [InlineData("at 7 o'clock pm", "12-23 19:00")]
    [InlineData("at 3 o'clock", "12-23 15:00")]
    public void Moments(string text, string at)
        => Assert.Equal(at, At(text));

    [Theory]
    [InlineData("at 7", "12-24 07:00 or 12-23 19:00")]
    [InlineData("at 7:30", "12-24 07:30 or 12-23 19:30")]
    [InlineData("tomorrow at 8", "12-24 08:00 or 12-24 20:00")]
    [InlineData("friday at eleven", "12-25 11:00 or 12-25 23:00")]
    public void Morning_or_evening_is_asked(string text, string both) => Assert.Equal(both, At(text));

    [Fact]
    public void Only_one_is_left_today() => Assert.Equal("12-23 19:00", At("today at 7"));

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("at the office")]
    [InlineData("at 25")]
    [InlineData("in a while")]
    [InlineData("today at 1")] // already over
    [InlineData("at 4 to call sam")]
    public void Not_moments(string text) => Assert.Null(At(text));

    [Fact]
    public void Clock_changes()
    {
        var toronto = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        // 2:30 doesn't exist on March 8, 2026; it means the first moment after the gap.
        Assert.Equal("03-08 03:00", At("tomorrow at 2:30 am", new DateTimeOffset(2026, 3, 7, 12, 0, 0, TimeSpan.FromHours(-5)), toronto));
        // 1:30 comes twice on November 1; the first counts.
        var twice = SpokenTime.Moment("tomorrow at 1:30 am", new DateTimeOffset(2026, 10, 31, 12, 0, 0, TimeSpan.FromHours(-4)), toronto)!;
        Assert.Equal(TimeSpan.FromHours(-4), twice.At.Offset);
        // The time on the wall counts, not the hours in between.
        Assert.Equal("03-08 09:00", At("tomorrow at 9 am", new DateTimeOffset(2026, 3, 7, 12, 0, 0, TimeSpan.FromHours(-5)), toronto));
    }

    [Theory]
    [InlineData(0, 90, "4 PM")]
    [InlineData(0, 75, "3:45 PM")]
    [InlineData(1, 0, "2:30 PM tomorrow")]
    [InlineData(-1, 0, "2:30 PM yesterday")]
    [InlineData(2, 0, "2:30 PM on Friday")]
    [InlineData(20, 0, "2:30 PM on January 12")]
    public void Said_back(int days, int minutes, string text) => Assert.Equal(text, SpokenTime.Say(Now.AddDays(days).AddMinutes(minutes), Now, TimeZoneInfo.Utc));

    [Theory]
    [InlineData(1, "1 second")]
    [InlineData(60, "1 minute")]
    [InlineData(150, "2 minutes and 30 seconds")]
    [InlineData(4800, "1 hour and 20 minutes")]
    [InlineData(754, "13 minutes")]
    [InlineData(90061, "1 day, 1 hour and 1 minute")]
    [InlineData(0, "1 second")]
    public void Lengths_said(int seconds, string text) => Assert.Equal(text, SpokenTime.Say(TimeSpan.FromSeconds(seconds)));
}
