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
    public void Dates() => Each(
    [
        ("a week from now", "2026-12-30 14:30"), ("2 hours from now", "2026-12-23 16:30"),
        ("3 days from today at 4 pm", "2026-12-26 16:00"), ("at 3 pm a week from now", "2026-12-30 15:00"),
        ("two weeks from today", "2027-01-06 09:00"),
        ("January 8", "2027-01-08 09:00"),           // the next one, so next year
        ("on January 8th at 3 PM", "2027-01-08 15:00"), ("jan 8, 2028", "2028-01-08 09:00"),
        ("December 24th", "2026-12-24 09:00"), ("on december twenty fourth at noon", "2026-12-24 12:00"),
        ("march the twenty first", "2027-03-21 09:00"), ("february 29", "2028-02-29 09:00")
    ], (text, at) => Assert.Equal(at, SpokenTime.Moment(text, Now, TimeZoneInfo.Utc)?.At.ToString("yyyy-MM-dd HH:mm")));

    [Fact]
    public void Not_dates() => Each(["February 30", "January 8, 2026", "march", "may 40", "a week from"], text => Assert.Null(At(text)));

    [Fact]
    public void Beforehand() => Each(
    [
        ("the day before", "12-29 14:30"), ("remind me two days before.", "12-28 14:30"), ("a week before", "12-23 14:30"), ("an hour before", "12-30 13:30"),
        ("one day in advance", "12-29 14:30"), ("2 days", "12-28 14:30"), ("the night before", "12-29 20:00"), ("the day before at 9 am", "12-29 09:00"),
        ("the day before in the evening", "12-29 18:00")
    ], (text, at) => Assert.Equal(at, SpokenTime.Before(text, Now.AddDays(7), TimeZoneInfo.Utc)?.ToString("MM-dd HH:mm")));

    [Fact]
    public void Not_beforehand() => Each(["before", "the dentist", "the day before tomorrow", "what's the weather", ""], text => Assert.Null(SpokenTime.Before(text, Now.AddDays(7), TimeZoneInfo.Utc)));

    [Fact]
    public void Days_keep_the_time_when_the_clocks_change()
    {
        var toronto = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var friday = new DateTimeOffset(2026, 3, 6, 12, 0, 0, TimeSpan.FromHours(-5));
        Assert.Equal("03-13 12:00", At("a week from now", friday, toronto));
        Assert.Equal(friday, SpokenTime.Before("a week before", new DateTimeOffset(2026, 3, 13, 12, 0, 0, TimeSpan.FromHours(-4)), toronto));
    }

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
        (0, 90, "4 PM"), (1, 0, "2:30 PM tomorrow"), (2, 0, "2:30 PM on Friday"), (20, 0, "2:30 PM on January 12"), (362, 0, "2:30 PM on December 20, 2027")
    ], (days, minutes, text) => Assert.Equal(text, SpokenTime.Say(Now.AddDays(days).AddMinutes(minutes), Now, TimeZoneInfo.Utc)));

    [Fact]
    public void Lengths_said() => Each([(60, "1 minute"), (4800, "1 hour and 20 minutes"), (90061, "1 day, 1 hour and 1 minute")], (seconds, text) =>
        Assert.Equal(text, SpokenTime.Say(TimeSpan.FromSeconds(seconds))));
}
