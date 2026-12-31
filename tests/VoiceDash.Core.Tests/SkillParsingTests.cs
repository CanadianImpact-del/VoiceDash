using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Things VoiceDash answers itself, without Claude: time, date, weather and web search.</summary>
public class SkillParsingTests
{
    private readonly CommandParser _parser = new("computer");

    [Fact]
    public void Time() => Each(["Computer, what's the time?", "can you tell me the time please"], spoken =>
        Assert.Equal(CommandKind.Time, _parser.Parse(spoken).Kind));

    [Fact]
    public void Date() => Each(["What's the date today?", "what day is it"], spoken => Assert.Equal(CommandKind.Date, _parser.Parse(spoken).Kind));

    [Fact]
    public void Weather() => Each<string, string?>(
    [
        ("what's the weather", null), ("what's the weather in Toronto", "toronto"), ("weather for tomorrow in Toronto", "toronto")
    ], (spoken, place) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Weather, cmd.Kind);
        Assert.Equal(place, cmd.Target);
    });

    [Fact]
    public void Search_with_words() => Each(
    [
        ("computer search cheap flights to Vancouver", "cheap flights to vancouver"),
        ("look the capital of Peru up", "the capital of peru"), ("can you search for rust tutorials for me please", "rust tutorials")
    ], (spoken, query) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Search, cmd.Kind);
        Assert.Equal(query, cmd.Target);
    });

    [Fact]
    public void Search_this_has_no_words_so_the_app_uses_the_clipboard() => Each(["computer search this for me", "search"], spoken =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Search, cmd.Kind);
        Assert.Null(cmd.Target);
    });

    [Fact]
    public void Questions_addressed_to_Claude_stay_with_Claude() => Each(
    [
        "Hey Claude, what's the weather in Toronto?", "hey claude what time is it"
    ], spoken => Assert.Equal(CommandKind.AskClaude, _parser.Parse(spoken).Kind));

    [Fact]
    public void Look_alike_sentences_are_not_skills() => Each(
    [
        "time to go home", // contains "time" but isn't asking for it
        "the weatherman was wrong"
    ], spoken =>
    {
        var kind = _parser.Parse(spoken).Kind;
        Assert.NotEqual(CommandKind.Time, kind);
        Assert.NotEqual(CommandKind.Search, kind);
        Assert.NotEqual(CommandKind.Weather, kind);
    });

    [Fact]
    public void Open_still_launches_apps() =>
        Assert.Equal(CommandKind.Launch, _parser.Parse("computer open spotify").Kind);
}

public class WeatherDayTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void Asks_about_a_day() => Each<string, string?, string?>(
    [
        ("Dwayne, what's the temperature for tomorrow?", null, "tomorrow"),
        ("what's the forecast for the whole week in Hamilton", "hamilton", "week"),
        ("what's the weather on Saturday in Ottawa", "ottawa", "saturday"), ("will it rain tomorrow", null, "tomorrow"),
        ("what's the weather right now", null, null)
    ], (spoken, place, when) => Assert.Equal(new VoiceCommand(CommandKind.Weather, place, Text: when), Assert.Single(Parser.ParseAll(spoken))));

    private static readonly DateOnly Fri = new(2027, 1, 1); // a Friday

    private static List<DayForecast> Week() =>
        Enumerable.Range(0, 7).Select(i => new DayForecast(Fri.AddDays(i), i == 1 ? 73 : 2, 3 - i, -4 - i, i == 1 ? 80 : 10)).ToList();

    [Fact]
    public void The_weekend_is_saturday_and_sunday() =>
        Assert.Equal("This weekend in Toronto: Saturday snow, 2 and minus 5, snow likely; Sunday partly cloudy, 1 and minus 6.",
            WeatherText.Report("Toronto", "weekend", Week(), "now"));

    [Fact]
    public void A_day_name_is_the_next_one() =>
        Assert.StartsWith("Wednesday in Toronto: partly cloudy, a high of minus 2", WeatherText.Report("Toronto", "wednesday", Week(), "now"));
}
