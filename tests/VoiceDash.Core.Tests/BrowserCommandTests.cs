using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class BrowserCommandTests
{
    private readonly CommandParser _parser = new("dwayne");

    [Fact]
    public void New_tab() => Each<string, string?>(
    [
        ("Dwayne, open a new tab", null), ("open new tab in google chrome", "google chrome"), ("open a new chrome tab", "chrome")
    ], (spoken, browser) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.NewTab, cmd.Kind);
        Assert.Equal(browser, cmd.Target);
    });

    [Fact]
    public void Close_tab() => Each(["Dwayne, close this tab.", "close the current tab"], spoken => Assert.Equal(CommandKind.CloseTab, _parser.Parse(spoken).Kind));

    /// <summary>It was taken for a question about the page, which sent the page to Claude.</summary>
    [Fact]
    public void Close_tab_in_a_browser_that_is_named() => Each(
    [
        ("Dwayne, close this tab in Edge.", "Edge"), ("close the current tab in Chrome", "Chrome")
    ], (spoken, browser) => Assert.Equal(new VoiceCommand(CommandKind.CloseTab, Browser: browser), _parser.Parse(spoken)));

    [Fact]
    public void Websites() => Each<string, string>(
    [
        ("Dwayne, go to YouTube.", "youtube"), ("open reddit dot com", "reddit dot com"), ("open YouTube in a new tab", "youtube")
    ], (spoken, target) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.OpenWebsite, cmd.Kind);
        Assert.Equal(target, cmd.Target);
    });

    [Fact]
    public void Apps_are_unchanged() => Each(
    [
        ("close spotify", CommandKind.Close), // apps are still apps
        ("open youtube", CommandKind.Launch) // the app falls back to the website when there's no such app
    ], (spoken, kind) => Assert.Equal(kind, _parser.Parse(spoken).Kind));

    [Fact]
    public void Addresses() => Each(
    [
        ("youtube", "https://www.youtube.com/"), ("reddit com", "https://reddit.com/"), ("bbc co uk", "https://bbc.co.uk/"),
        ("https://example.org", "https://example.org/")
    ], (spoken, url) => Assert.Equal(url, WebSites.Resolve(spoken)?.ToString()));

    [Fact]
    public void Unknown_names_have_no_address() => Each(["my bank", "com", ""], spoken => Assert.Null(WebSites.Resolve(spoken)));
}
