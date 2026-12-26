using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Things VoiceDash answers itself, without Claude: time, date, weather and web search.</summary>
public class SkillParsingTests
{
    private readonly CommandParser _parser = new("computer");

    [Theory]
    [InlineData("what time is it")]
    [InlineData("Computer, what's the time?")]
    [InlineData("computer tell me the time")]
    [InlineData("whats the time")]
    [InlineData("can you tell me the time please")]
    public void Time(string spoken) => Assert.Equal(CommandKind.Time, _parser.Parse(spoken).Kind);

    [Theory]
    [InlineData("computer tell me the date")]
    [InlineData("What's the date today?")]
    [InlineData("what day is it")]
    [InlineData("today's date")]
    [InlineData("Computer, what’s today’s date")] // curly apostrophes
    public void Date(string spoken) => Assert.Equal(CommandKind.Date, _parser.Parse(spoken).Kind);

    [Theory]
    [InlineData("computer tell me the weather for here", null)]
    [InlineData("what's the weather", null)]
    [InlineData("how's the weather outside", null)]
    [InlineData("weather today", null)]
    [InlineData("what's the temperature right now", null)]
    [InlineData("what's the weather in Toronto", "toronto")]
    [InlineData("computer, weather for New York City", "new york city")]
    [InlineData("what's the forecast for Hamilton tomorrow", "hamilton")]
    [InlineData("weather for tomorrow in Toronto", "toronto")]
    [InlineData("what's the weather like in Paris today", "paris")]
    public void Weather(string spoken, string? place)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Weather, cmd.Kind);
        Assert.Equal(place, cmd.Target);
    }

    [Theory]
    [InlineData("computer search cheap flights to Vancouver", "cheap flights to vancouver")]
    [InlineData("search for how to bake bread", "how to bake bread")]
    [InlineData("search the web for McMaster parking", "mcmaster parking")]
    [InlineData("look up the capital of Peru", "the capital of peru")]
    [InlineData("look the capital of Peru up", "the capital of peru")]
    [InlineData("google best pizza near me", "best pizza near me")]
    [InlineData("search for raptors score online", "raptors score")]
    [InlineData("can you search for rust tutorials for me please", "rust tutorials")]
    [InlineData("search for the weather in Toronto", "the weather in toronto")] // a search, not a weather report
    public void Search_with_words(string spoken, string query)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Search, cmd.Kind);
        Assert.Equal(query, cmd.Target);
    }

    [Theory]
    [InlineData("computer search this for me")]
    [InlineData("search this")]
    [InlineData("look it up")]
    [InlineData("search that online")]
    [InlineData("search")]
    public void Search_this_has_no_words_so_the_app_uses_the_clipboard(string spoken)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Search, cmd.Kind);
        Assert.Null(cmd.Target);
    }

    [Theory]
    [InlineData("Hey Claude, what's the weather in Toronto?")]
    [InlineData("hey claude what time is it")]
    public void Questions_addressed_to_Claude_stay_with_Claude(string spoken) =>
        Assert.Equal(CommandKind.AskClaude, _parser.Parse(spoken).Kind);

    [Theory]
    [InlineData("time to go home")]        // contains "time" but isn't asking for it
    [InlineData("searching is hard")]      // starts with "search" but isn't the verb
    [InlineData("the weatherman was wrong")]
    public void Look_alike_sentences_are_not_skills(string spoken)
    {
        var kind = _parser.Parse(spoken).Kind;
        Assert.NotEqual(CommandKind.Time, kind);
        Assert.NotEqual(CommandKind.Search, kind);
        Assert.NotEqual(CommandKind.Weather, kind);
    }

    [Fact]
    public void Open_still_launches_apps() =>
        Assert.Equal(CommandKind.Launch, _parser.Parse("computer open spotify").Kind);
}
