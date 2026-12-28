using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SequenceTests
{
    private static readonly CommandParser Parser = new("dwayne");

    private static VoiceCommand[] All(string text) => Parser.ParseAll(text).ToArray();

    [Fact]
    public void The_request_that_failed_becomes_one_search_in_edge()
    {
        var c = Assert.Single(All("Dwayne, open Edge, make a new tab and search for Google Earth."));
        Assert.Equal(new VoiceCommand(CommandKind.Search, "google earth", Browser: "Edge"), c);
    }

    [Theory]
    [InlineData("Dwayne, open Chrome and go to YouTube.", CommandKind.OpenWebsite, "youtube", "Chrome")]
    [InlineData("open a new tab in Chrome and search for apples", CommandKind.Search, "apples", "Chrome")]
    [InlineData("open firefox then open reddit.com", CommandKind.OpenWebsite, "reddit com", "Firefox")]
    [InlineData("new tab and go to github", CommandKind.OpenWebsite, "github", null)]
    public void Opening_a_browser_or_tab_just_to_use_it_merges(string text, CommandKind kind, string target, string? browser) =>
        Assert.Equal(new VoiceCommand(kind, target, Browser: browser), Assert.Single(All(text)));

    [Fact]
    public void Unrelated_commands_run_in_order()
    {
        var c = All("Dwayne, open Notepad and tell me the time.");
        Assert.Equal([CommandKind.Launch, CommandKind.Time], c.Select(x => x.Kind));
        Assert.Equal("notepad", c[0].Target);
    }

    [Fact]
    public void A_browser_opened_without_a_web_command_after_it_is_just_opened()
    {
        var c = All("open edge and what's the weather");
        Assert.Equal([CommandKind.Launch, CommandKind.Weather], c.Select(x => x.Kind));
    }

    [Fact]
    public void Open_chrome_and_a_new_tab_opens_the_tab_in_chrome() =>
        Assert.Equal(new VoiceCommand(CommandKind.NewTab, "Chrome"), Assert.Single(All("open chrome and make a new tab")));

    [Theory]
    [InlineData("search for salt and pepper", "salt and pepper")]          // "and" inside a search
    [InlineData("search for rock, paper, scissors", "rock paper scissors")]
    public void And_inside_a_command_doesnt_split_it(string text, string query) =>
        Assert.Equal(new VoiceCommand(CommandKind.Search, query), Assert.Single(All(text)));

    [Fact]
    public void Fillers_before_the_first_command_are_fine()
    {
        var c = All("Dwayne, can you, open Notepad and then close Paint");
        Assert.Equal([CommandKind.Launch, CommandKind.Close], c.Select(x => x.Kind));
    }

    [Theory]
    [InlineData("Hey Claude, open Edge and tell me a joke")]   // Claude questions are never split
    [InlineData("Dwayne, open Edge and tell me a joke")]       // one part isn't a command: Claude gets it all
    public void Questions_stay_whole(string text) => Assert.Single(All(text));

    [Theory]
    [InlineData("search for google earth in chrome", CommandKind.Search, "google earth", "Chrome")]
    [InlineData("look up cheap flights on edge", CommandKind.Search, "cheap flights", "Edge")]
    [InlineData("open youtube in microsoft edge", CommandKind.OpenWebsite, "youtube", "Edge")]
    [InlineData("go to reddit.com in firefox", CommandKind.OpenWebsite, "reddit com", "Firefox")]
    public void A_browser_can_be_named_at_the_end(string text, CommandKind kind, string target, string browser) =>
        Assert.Equal(new VoiceCommand(kind, target, Browser: browser), Parser.Parse(text));

    [Theory]
    [InlineData("search for things to do in toronto")]  // "toronto" isn't a browser
    [InlineData("open chrome")]                          // an app, not a website
    public void Not_every_in_is_a_browser(string text) => Assert.Null(Parser.Parse(text).Browser);

    [Fact]
    public void New_tab_in_chrome_still_works() =>
        Assert.Equal(new VoiceCommand(CommandKind.NewTab, "chrome"), Parser.Parse("open a new tab in chrome"));
}
