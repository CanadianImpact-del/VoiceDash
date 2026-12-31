using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class BrowserCommandTests
{
    private readonly CommandParser _parser = new("dwayne");

    [Theory]
    [InlineData("Dwayne, open a new tab", null)]
    [InlineData("new tab", null)]
    [InlineData("Dwayne, open a new tab in Chrome.", "chrome")]
    [InlineData("open new tab in google chrome", "google chrome")]
    [InlineData("open a new chrome tab", "chrome")]
    [InlineData("can you open another new tab please", null)]
    public void New_tab(string spoken, string? browser)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.NewTab, cmd.Kind);
        Assert.Equal(browser, cmd.Target);
    }

    [Theory]
    [InlineData("Dwayne, close this tab.")]
    [InlineData("close tab")]
    [InlineData("close the current tab")]
    public void Close_tab(string spoken) => Assert.Equal(CommandKind.CloseTab, _parser.Parse(spoken).Kind);

    /// <summary>It was taken for a question about the page, which sent the page to Claude.</summary>
    [Theory]
    [InlineData("Dwayne, close this tab in Edge.", "Edge")]
    [InlineData("close the current tab in Chrome", "Chrome")]
    public void Close_tab_in_a_browser_that_is_named(string spoken, string browser) =>
        Assert.Equal(new VoiceCommand(CommandKind.CloseTab, Browser: browser), _parser.Parse(spoken));

    [Theory]
    [InlineData("Dwayne, go to YouTube.", "youtube")]
    [InlineData("open reddit.com", "reddit com")]
    [InlineData("open reddit dot com", "reddit dot com")]
    [InlineData("open YouTube in a new tab", "youtube")]
    [InlineData("take me to the weather network", "the weather network")]
    [InlineData("visit bbc.co.uk", "bbc co uk")]
    public void Websites(string spoken, string target)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.OpenWebsite, cmd.Kind);
        Assert.Equal(target, cmd.Target);
    }

    [Theory]
    [InlineData("close spotify", CommandKind.Close)]   // apps are still apps
    [InlineData("open chrome", CommandKind.Launch)]
    [InlineData("open youtube", CommandKind.Launch)]   // the app falls back to the website when there's no such app
    public void Apps_are_unchanged(string spoken, CommandKind kind) => Assert.Equal(kind, _parser.Parse(spoken).Kind);

    [Theory]
    [InlineData("youtube", "https://www.youtube.com/")]
    [InlineData("YouTube website", "https://www.youtube.com/")]
    [InlineData("reddit com", "https://reddit.com/")]
    [InlineData("reddit dot com", "https://reddit.com/")]
    [InlineData("www.cbc.ca", "https://cbc.ca/")]
    [InlineData("bbc co uk", "https://bbc.co.uk/")]
    [InlineData("https://example.org", "https://example.org/")]
    [InlineData("the weather network", "https://www.theweathernetwork.com/")]
    [InlineData("hacker news dot com", "https://hackernews.com/")]
    public void Addresses(string spoken, string url) => Assert.Equal(url, WebSites.Resolve(spoken)?.ToString());

    [Theory]
    [InlineData("my bank")]
    [InlineData("com")]
    [InlineData("")]
    public void Unknown_names_have_no_address(string spoken) => Assert.Null(WebSites.Resolve(spoken));
}
