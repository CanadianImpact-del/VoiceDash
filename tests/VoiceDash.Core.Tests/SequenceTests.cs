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

    [Fact]
    public void Opening_a_browser_or_tab_just_to_use_it_merges() => Each<string, CommandKind, string, string?>(
    [
        ("Dwayne, open Chrome and go to YouTube.", CommandKind.OpenWebsite, "youtube", "Chrome"),
        ("new tab and go to github", CommandKind.OpenWebsite, "github", null)
    ], (text, kind, target, browser) => Assert.Equal(new VoiceCommand(kind, target, Browser: browser), Assert.Single(All(text))));

    [Fact]
    public void Unrelated_commands_run_in_order()
    {
        var c = All("Dwayne, open Notepad and tell me the time.");
        Assert.Equal([CommandKind.Launch, CommandKind.Time], c.Select(x => x.Kind));
        Assert.Equal("notepad", c[0].Target);
    }

    [Fact]
    public void Open_chrome_and_a_new_tab_opens_the_tab_in_chrome() =>
        Assert.Equal(new VoiceCommand(CommandKind.NewTab, "Chrome"), Assert.Single(All("open chrome and make a new tab")));

    [Fact]
    public void And_inside_a_command_doesnt_split_it() => Each(
    [
        ("search for salt and pepper", "salt and pepper"), // "and" inside a search
        ("search for rock, paper, scissors", "rock paper scissors")
    ], (text, query) => Assert.Equal(new VoiceCommand(CommandKind.Search, query), Assert.Single(All(text))));

    [Fact]
    public void Questions_stay_whole() => Each(
    [
        "Hey Claude, open Edge and tell me a joke", // Claude questions are never split
        "Dwayne, open Edge and tell me a joke" // one part isn't a command: Claude gets it all
    ], text => Assert.Single(All(text)));

    [Fact]
    public void A_browser_can_be_named_at_the_end() => Each(
    [
        ("search for google earth in chrome", CommandKind.Search, "google earth", "Chrome"),
        ("open youtube in microsoft edge", CommandKind.OpenWebsite, "youtube", "Edge")
    ], (text, kind, target, browser) => Assert.Equal(new VoiceCommand(kind, target, Browser: browser), Parser.Parse(text)));

    [Fact]
    public void Not_every_in_is_a_browser() => Each(
    [
        "search for things to do in toronto", // "toronto" isn't a browser
        "open chrome" // an app, not a website
    ], text => Assert.Null(Parser.Parse(text).Browser));

    [Fact]
    public void New_tab_in_chrome_still_works() =>
        Assert.Equal(new VoiceCommand(CommandKind.NewTab, "chrome"), Parser.Parse("open a new tab in chrome"));
}
