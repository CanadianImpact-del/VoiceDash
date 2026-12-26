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
    public void Several_tags_in_order_but_at_most_three()
    {
        var (_, actions) = ActionTags.Extract("[[open: A]] [[open: B]] [[close: C]] [[open: D]]");
        Assert.Equal(["A", "B", "C"], actions.Select(a => a.Target));
    }

    [Theory]
    [InlineData("[[delete: everything]]")]  // only open and close exist
    [InlineData("[open: Paint]")]           // single brackets
    [InlineData("[[open: ]]")]
    public void Anything_else_is_not_an_action(string reply) => Assert.Empty(ActionTags.Extract(reply).Actions);
}
