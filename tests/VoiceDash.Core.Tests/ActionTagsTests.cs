using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class ActionTagsTests
{
    [Fact]
    public void Plain_answers_have_no_actions()
    {
        var (spoken, actions) = ActionTags.Extract("How about Mochi or Luna?");
        Assert.Equal("How about Mochi or Luna?", spoken);
        Assert.Empty(actions);
    }

    [Fact]
    public void Open_tag_is_removed_from_the_spoken_text()
    {
        var (spoken, actions) = ActionTags.Extract("Sure, opening Paint for you.\n[[open: Paint]]");
        Assert.Equal("Sure, opening Paint for you.", spoken);
        Assert.Equal(new ActionTag("launch_app", "Paint"), Assert.Single(actions));
    }

    [Theory]
    [InlineData("[[close: Microsoft Edge]]", "close_app", "Microsoft Edge")]
    [InlineData("[[ CLOSE :  Spotify  ]]", "close_app", "Spotify")]
    [InlineData("[[launch: Visual Studio Code]]", "launch_app", "Visual Studio Code")]
    public void Tags_are_read_loosely(string reply, string action, string target) =>
        Assert.Equal(new ActionTag(action, target), Assert.Single(ActionTags.Extract(reply).Actions));

    [Fact]
    public void Several_tags_in_order_but_at_most_five()
    {
        var (_, actions) = ActionTags.Extract("[[open: A]] [[open: B]] [[close: C]] [[open: D]] [[open: E]] [[open: F]]");
        Assert.Equal(["A", "B", "C", "D", "E"], actions.Select(a => a.Target));
    }

    [Theory]
    [InlineData("[[delete: everything]]")]  // not an action VoiceDash has
    [InlineData("[[search: ]]")]
    [InlineData("[[scroll: sideways]]")]
    [InlineData("[open: Paint]")]           // single brackets
    [InlineData("[[open: ]]")]
    public void Anything_else_is_not_an_action(string reply) => Assert.Empty(ActionTags.Extract(reply).Actions);

    [Theory]
    [InlineData("[[search: google earth]]", "search", "google earth", null)]
    [InlineData("[[search: google earth | Edge]]", "search", "google earth", "Edge")]
    [InlineData("[[website: youtube.com | google chrome]]", "open_website", "youtube.com", "Chrome")]
    [InlineData("[[go to: reddit]]", "open_website", "reddit", null)]
    [InlineData("[[new tab]]", "new_tab", "", null)]
    [InlineData("[[New Tab: Firefox]]", "new_tab", "", "Firefox")]
    [InlineData("[[close tab]]", "close_tab", "", null)]
    [InlineData("[[switch tab: next]]", "switch_tab", "next", null)]
    [InlineData("[[switch tab: YouTube | Chrome]]", "switch_tab", "youtube", "Chrome")]
    [InlineData("[[scroll: Down]]", "scroll", "down", null)]
    [InlineData("[[scroll: end]]", "scroll", "bottom", null)]
    [InlineData("[[here: wikipedia]]", "navigate_tab", "wikipedia", null)]
    [InlineData("[[find: pirates]]", "find_in_page", "pirates", null)]
    [InlineData("[[site search: black holes]]", "site_search", "black holes", null)]
    [InlineData("[[feature: set a timer by voice]]", "offer_feature", "set a timer by voice", null)]
    [InlineData("[[make website: a coffee importer]]", "offer_website", "a coffee importer", null)]
    [InlineData("[[feature: build a sample website from the user's description, save it as a file on the PC and open it in the browser, starting with a home page for a coffee import business]]",
        "offer_feature", "build a sample website from the user's description, save it as a file on the PC and open it in the browser, starting with a home page for a coffee import business", null)]
    [InlineData("[[Site Search: cats | Edge]]", "site_search", "cats", "Edge")]
    [InlineData("[[front: Blender]]", "focus_app", "Blender", null)]
    [InlineData("[[fullscreen]]", "fullscreen", "", null)]
    [InlineData("[[exit fullscreen]]", "exit_fullscreen", "", null)]
    [InlineData("[[maximize: Blender]]", "maximize", "Blender", null)]
    [InlineData("[[folder: downloads]]", "open_folder", "downloads", null)]
    [InlineData("[[store: minecraft]]", "store_search", "minecraft", null)]
    public void Web_tags(string reply, string action, string target, string? browser) =>
        Assert.Equal(new ActionTag(action, target, browser), Assert.Single(ActionTags.Extract("Okay. " + reply).Actions));

    [Fact]
    public void Close_tab_isnt_mistaken_for_closing_an_app() =>
        Assert.Equal("close_tab", Assert.Single(ActionTags.Extract("[[close tab]]").Actions).Action);

    [Theory]
    [InlineData(1600)]
    [InlineData(5000)]
    public void A_long_description_is_cut_and_never_shown_as_text(int length)
    {
        var words = string.Join(' ', Enumerable.Repeat("coffee", length / 7));
        var stream = new TagStream();
        var said = "";
        foreach (var part in $"Here it is. [[make website: {words}]]".Chunk(37)) said += stream.Push(new string(part));
        Assert.Equal("Here it is.", (said + stream.Flush()).Trim());
        var action = Assert.Single(stream.Actions);
        Assert.Equal("offer_website", action.Action);
        Assert.InRange(action.Target.Length, 1000, ToolRegistry.MaxDescriptionLength);
        Assert.EndsWith("coffee…", action.Target);
        Assert.Empty(ActionTags.Extract($"[[search: {words}]]").Actions); // the others keep their limit
    }
}
