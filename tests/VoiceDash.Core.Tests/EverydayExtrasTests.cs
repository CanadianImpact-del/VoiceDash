using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Requests the user actually made that VoiceDash couldn't do yet.</summary>
public class EverydayExtrasTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Theory]
    [InlineData("Dwayne, on this tab, go to Wikipedia.", "wikipedia")]
    [InlineData("Dwayne, on the current tab, go to Google Earth.", "google earth")]
    [InlineData("go to youtube in this tab", "youtube")]
    [InlineData("open reddit on the same tab", "reddit")]
    [InlineData("change this tab to github", "github")]
    public void Changing_the_current_tab(string text, string site) =>
        Assert.Equal(new VoiceCommand(CommandKind.NavigateTab, site), Parser.Parse(text));

    [Fact]
    public void Changing_the_current_tab_isnt_also_a_page_question() =>
        Assert.Single(Parser.ParseAll("Dwayne, on this tab, go to Wikipedia."));

    [Theory]
    [InlineData("Dwayne, in this Wikipedia page, search for \"pirates.\"", "pirates")]
    [InlineData("find pirates on this page", "pirates")]
    [InlineData("search this page for treasure maps", "treasure maps")]
    [InlineData("look for the word captain on the page", "captain")]
    public void Finding_on_the_page(string text, string words) =>
        Assert.Equal(new VoiceCommand(CommandKind.FindInPage, words), Parser.Parse(text));

    [Theory]
    [InlineData("Dwayne, bring a Microsoft Edge to the front.", "microsoft edge")]
    [InlineData("bring blender to the front", "blender")]
    [InlineData("put discord in the foreground", "discord")]
    [InlineData("focus on spotify", "spotify")]
    [InlineData("switch to blender", "blender")]   // no tab by that name: the app (decided when it runs)
    public void Bringing_an_app_forward(string text, string app)
    {
        var c = Parser.Parse(text);
        Assert.Equal(app, c.Target);
        Assert.True(c.Kind is CommandKind.FocusApp or CommandKind.SwitchTab);
    }

    [Theory]
    [InlineData("Dwayne, set it to the front.")]
    [InlineData("bring it to the front")]
    public void It_means_the_app_opened_last(string text) =>
        Assert.Equal(new VoiceCommand(CommandKind.FocusApp), Parser.Parse(text));

    [Theory]
    [InlineData("Dwayne, make the Edge tab fullscreen.", "fullscreen", "edge")]
    [InlineData("go full screen", "fullscreen", null)]
    [InlineData("exit full screen", "exit fullscreen", null)]
    [InlineData("make blender full screen", "fullscreen", "blender")]
    [InlineData("maximize blender", "maximize", "blender")]
    [InlineData("minimize discord", "minimize", "discord")]
    [InlineData("maximise this window", "maximize", null)]
    [InlineData("restore it", "restore", null)]
    public void Window_size(string text, string action, string? app) =>
        Assert.Equal(new VoiceCommand(CommandKind.WindowSize, action, Text: app), Parser.Parse(text));

    [Fact]
    public void Searching_for_fullscreen_things_is_still_a_search() =>
        Assert.Equal(CommandKind.Search, Parser.Parse("search for full screen games").Kind);

    [Theory]
    [InlineData("open my downloads", "downloads")]
    [InlineData("open the downloads folder", "downloads")]
    [InlineData("show me my pictures", "pictures")]
    [InlineData("open documents", "documents")]
    [InlineData("go to my desktop folder", "desktop")]
    public void Folders(string text, string folder) =>
        Assert.Equal(new VoiceCommand(CommandKind.OpenFolder, folder), Parser.Parse(text));

    [Theory]
    [InlineData("what did I download recently?")]
    [InlineData("what did I just download")]
    [InlineData("show me my recent downloads")]
    [InlineData("what's in my downloads")]
    public void Recent_downloads(string text) => Assert.Equal(CommandKind.RecentDownloads, Parser.Parse(text).Kind);

    [Theory]
    [InlineData("Dwayne, search for Blender on Microsoft Store.", "blender")]
    [InlineData("search the microsoft store for minecraft", "minecraft")]
    [InlineData("find spotify in the store", "spotify")]
    public void Store_search(string text, string words) =>
        Assert.Equal(new VoiceCommand(CommandKind.StoreSearch, words), Parser.Parse(text));

    [Theory]
    [InlineData("open three tabs", null, "3")]
    [InlineData("open 2 new tabs in chrome", "Chrome", "2")]
    [InlineData("Dwayne, open Edge with three tabs.", "Edge", "3")]
    public void Several_tabs(string text, string? browser, string count) =>
        Assert.Equal(new VoiceCommand(CommandKind.NewTab, browser, Text: count), Parser.Parse(text));
}
