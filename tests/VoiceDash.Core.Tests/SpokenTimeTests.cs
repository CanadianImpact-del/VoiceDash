using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SpokenTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 30, 0, TimeSpan.Zero); // a Wednesday

    private static string? At(string text, DateTimeOffset? now = null, TimeZoneInfo? zone = null) => SpokenTime.Moment(text, now ?? Now, zone ?? TimeZoneInfo.Utc) is not { } w ? null
        : w.At.ToString("MM-dd HH:mm") + (w.Other is { } o ? " or " + o.ToString("MM-dd HH:mm") : "");

    [Fact]
    public void Lengths() => Each(
    [
        ("twenty five minutes", 1500), ("an hour and a half", 5400), ("a quarter of an hour", 900), ("1 hour and 20 minutes", 4800),
        ("two minutes and thirty seconds", 150)
    ], (text, seconds) => Assert.Equal(TimeSpan.FromSeconds(seconds), SpokenTime.Duration(text)));

    [Fact]
    public void Not_lengths() => Each(["ten", "zero minutes", "ten minutes of fame"], text => Assert.Null(SpokenTime.Duration(text)));

    [Fact]
    public void Moments() => Each(
    [
        ("in 20 minutes", "12-23 14:50"),
        ("at 4", "12-23 16:00"),                     // nobody means four in the morning
        ("at 4 am", "12-24 04:00"),
        ("at 2", "12-24 14:00"),                     // today's has passed
        ("at 16:45", "12-23 16:45"),
        ("at quarter to four", "12-23 15:45"),
        ("tomorrow morning", "12-24 09:00"),
        ("at 7 tomorrow morning", "12-24 07:00"),
        ("on friday at noon", "12-25 12:00"),
        ("at 730 pm", "12-23 19:30")
    ], (text, at) => Assert.Equal(at, At(text)));

    [Fact]
    public void Morning_or_evening_is_asked() => Each(
    [
        ("at 7", "12-24 07:00 or 12-23 19:00"), ("tomorrow at 8", "12-24 08:00 or 12-24 20:00")
    ], (text, both) => Assert.Equal(both, At(text)));

    [Fact]
    public void Only_one_is_left_today() => Assert.Equal("12-23 19:00", At("today at 7"));

    [Fact]
    public void Not_moments() => Each(
    [
        "at the office", "at 25",
        "today at 1" // already over
    ], text => Assert.Null(At(text)));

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

    [Fact]
    public void Said_back() => Each(
    [
        (0, 90, "4 PM"), (1, 0, "2:30 PM tomorrow"), (2, 0, "2:30 PM on Friday"), (20, 0, "2:30 PM on January 12")
    ], (days, minutes, text) => Assert.Equal(text, SpokenTime.Say(Now.AddDays(days).AddMinutes(minutes), Now, TimeZoneInfo.Utc)));

    [Fact]
    public void Lengths_said() => Each([(60, "1 minute"), (4800, "1 hour and 20 minutes"), (90061, "1 day, 1 hour and 1 minute")], (seconds, text) =>
        Assert.Equal(text, SpokenTime.Say(TimeSpan.FromSeconds(seconds))));
}
