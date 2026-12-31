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

    [Fact]
    public void Tags_are_read_loosely() => Each(
    [
        ("[[close: Microsoft Edge]]", "close_app", "Microsoft Edge"), ("[[ CLOSE :  Spotify  ]]", "close_app", "Spotify"),
        ("[[launch: Visual Studio Code]]", "launch_app", "Visual Studio Code")
    ], (reply, action, target) => Assert.Equal(new ActionTag(action, target), Assert.Single(ActionTags.Extract(reply).Actions)));

    [Fact]
    public void Several_tags_in_order_but_at_most_five()
    {
        var (_, actions) = ActionTags.Extract("[[open: A]] [[open: B]] [[close: C]] [[open: D]] [[open: E]] [[open: F]]");
        Assert.Equal(["A", "B", "C", "D", "E"], actions.Select(a => a.Target));
    }

    [Fact]
    public void Anything_else_is_not_an_action() => Each(
    [
        "[[delete: everything]]", // not an action VoiceDash has
        "[[search: ]]", "[[scroll: sideways]]",
        "[open: Paint]", // single brackets
        "[[open: ]]"
    ], reply => Assert.Empty(ActionTags.Extract(reply).Actions));

    [Fact]
    public void Web_tags() => Each<string, string, string, string?>(
    [
        ("[[search: google earth]]", "search", "google earth", null), ("[[website: youtube.com | google chrome]]", "open_website", "youtube.com", "Chrome"),
        ("[[New Tab: Firefox]]", "new_tab", "", "Firefox"), ("[[scroll: end]]", "scroll", "bottom", null),
        ("[[feature: set a timer by voice]]", "offer_feature", "set a timer by voice", null), ("[[front: Blender]]", "focus_app", "Blender", null),
        ("[[exit fullscreen]]", "exit_fullscreen", "", null), ("[[folder: downloads]]", "open_folder", "downloads", null)
    ], (reply, action, target, browser) => Assert.Equal(new ActionTag(action, target, browser), Assert.Single(ActionTags.Extract("Okay. " + reply).Actions)));

    [Fact]
    public void Close_tab_isnt_mistaken_for_closing_an_app() =>
        Assert.Equal("close_tab", Assert.Single(ActionTags.Extract("[[close tab]]").Actions).Action);

    [Fact]
    public void A_long_description_is_cut_and_never_shown_as_text() => Each([1600, 5000], length =>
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
    });
}
