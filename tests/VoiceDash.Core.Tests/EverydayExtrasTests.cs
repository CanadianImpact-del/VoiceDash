using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Requests the user actually made that VoiceDash couldn't do yet.</summary>
public class EverydayExtrasTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void Changing_the_current_tab() => Each(
    [
        ("Dwayne, on this tab, go to Wikipedia.", "wikipedia"), ("open reddit on the same tab", "reddit")
    ], (text, site) => Assert.Equal(new VoiceCommand(CommandKind.NavigateTab, site), Parser.Parse(text)));

    [Fact]
    public void Changing_the_current_tab_isnt_also_a_page_question() =>
        Assert.Single(Parser.ParseAll("Dwayne, on this tab, go to Wikipedia."));

    [Fact]
    public void Finding_on_the_page() => Each(
    [
        ("Dwayne, in this Wikipedia page, search for \"pirates.\"", "pirates"), ("look for the word captain on the page", "captain")
    ], (text, words) => Assert.Equal(new VoiceCommand(CommandKind.FindInPage, words), Parser.Parse(text)));

    [Fact]
    public void Bringing_an_app_forward() => Each(
    [
        ("Dwayne, bring a Microsoft Edge to the front.", "microsoft edge"), ("focus on spotify", "spotify")
    ], (text, app) =>
    {
        var c = Parser.Parse(text);
        Assert.Equal(app, c.Target);
        Assert.True(c.Kind is CommandKind.FocusApp or CommandKind.SwitchTab);
    });

    [Fact]
    public void It_means_the_app_opened_last() => Each(["Dwayne, set it to the front.", "bring it to the front"], text =>
        Assert.Equal(new VoiceCommand(CommandKind.FocusApp), Parser.Parse(text)));

    [Fact]
    public void Window_size() => Each<string, string, string?>(
    [
        ("Dwayne, make the Edge tab fullscreen.", "fullscreen", "edge"), ("exit full screen", "exit fullscreen", null),
        ("maximize blender", "maximize", "blender"), ("restore it", "restore", null)
    ], (text, action, app) => Assert.Equal(new VoiceCommand(CommandKind.WindowSize, action, Text: app), Parser.Parse(text)));

    [Fact]
    public void Searching_for_fullscreen_things_is_still_a_search() =>
        Assert.Equal(CommandKind.Search, Parser.Parse("search for full screen games").Kind);

    [Fact]
    public void Folders() => Each([("open my downloads", "downloads"), ("open documents", "documents")], (text, folder) =>
        Assert.Equal(new VoiceCommand(CommandKind.OpenFolder, folder), Parser.Parse(text)));

    [Fact]
    public void Recent_downloads() => Each(["what did I download recently?", "what's in my downloads"], text =>
        Assert.Equal(CommandKind.RecentDownloads, Parser.Parse(text).Kind));

    [Fact]
    public void Store_search() => Each(
    [
        ("Dwayne, search for Blender on Microsoft Store.", "blender"), ("find spotify in the store", "spotify")
    ], (text, words) => Assert.Equal(new VoiceCommand(CommandKind.StoreSearch, words), Parser.Parse(text)));

    [Fact]
    public void Several_tabs() => Each<string, string?, string>(
    [
        ("open three tabs", null, "3"), ("Dwayne, open Edge with three tabs.", "Edge", "3")
    ], (text, browser, count) => Assert.Equal(new VoiceCommand(CommandKind.NewTab, browser, Text: count), Parser.Parse(text)));
}
