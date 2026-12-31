using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class CommandParserTests
{
    private readonly CommandParser _parser = new("computer");

    [Fact]
    public void Launch_commands_extract_the_app_name() => Each(
    [
        ("Computer, open Spotify", "spotify"), ("Hey computer, launch Steam!", "steam"), ("run notepad++", "notepad++"),
        ("fire up the spotify app", "spotify"), ("could you open vs code for me", "vs code")
    ], (spoken, expected) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Launch, cmd.Kind);
        Assert.Equal(expected, cmd.Target);
    });

    [Fact]
    public void Close_commands_extract_the_app_name() => Each([("quit Spotify", "spotify"), ("shut down the chrome app", "chrome")], (spoken, expected) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Close, cmd.Kind);
        Assert.Equal(expected, cmd.Target);
    });

    [Fact]
    public void Empty_or_incomplete_phrases_do_nothing() => Each<string?>([null, "   ", "Computer!", "open", "Claude?"], spoken =>
    {
        Assert.Equal(CommandKind.None, _parser.Parse(spoken).Kind);
    });

    [Fact]
    public void Yes_variants_confirm() => Each(["Yeah.", "computer, do it"], spoken => Assert.Equal(CommandKind.Confirm, _parser.Parse(spoken).Kind));

    [Fact]
    public void No_variants_deny() => Each(
    [
        "Nope",
        "Don’t", // curly apostrophe from the recognizer
        "stop" // "stop" alone is a no, "stop spotify" is a close
    ], spoken => Assert.Equal(CommandKind.Deny, _parser.Parse(spoken).Kind));

    [Fact]
    public void Built_in_commands() => Each<string, CommandKind>(
    [
        ("open the dashboard", CommandKind.ShowDashboard), // not an app called "dashboard"
        ("computer minimize", CommandKind.HideDashboard), ("new conversation", CommandKind.NewConversation)
    ], (spoken, expected) => Assert.Equal(expected, _parser.Parse(spoken).Kind));

    [Fact]
    public void Claude_prefix_sends_the_original_wording() => Each(
    [
        ("Hey Claude, how do I take a screenshot?", "how do I take a screenshot?"),
        ("OK Claude: open whatever I use for music", "open whatever I use for music")
    ], (spoken, expected) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.AskClaude, cmd.Kind);
        Assert.Equal(expected, cmd.Text);
    });

    [Fact]
    public void Unknown_phrases_fall_back_to_Claude() => Each(
    [
        ("Computer, which app edits video?", "which app edits video?"), ("tell me a joke", "tell me a joke")
    ], (spoken, expected) =>
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.AskClaude, cmd.Kind);
        Assert.Equal(expected, cmd.Text);
    });

    [Fact]
    public void Wake_word_inside_a_sentence_is_not_stripped()
    {
        var cmd = _parser.Parse("open computer management");
        Assert.Equal(CommandKind.Launch, cmd.Kind);
        Assert.Equal("computer management", cmd.Target);
    }

    [Fact]
    public void Multi_word_wake_word_works()
    {
        var parser = new CommandParser("hey dash");
        var cmd = parser.Parse("Hey dash, open chrome");
        Assert.Equal(CommandKind.Launch, cmd.Kind);
        Assert.Equal("chrome", cmd.Target);
    }

    [Fact]
    public void Invalid_wake_words_are_rejected() => Each(["", "!!!", "Claude"], wake => Assert.Throws<ArgumentException>(() => new CommandParser(wake)));
}
