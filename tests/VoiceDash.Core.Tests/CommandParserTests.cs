using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class CommandParserTests
{
    private readonly CommandParser _parser = new("computer");

    [Theory]
    [InlineData("open spotify", "spotify")]
    [InlineData("Computer, open Spotify", "spotify")]
    [InlineData("computer open spotify", "spotify")]
    [InlineData("Hey computer, launch Steam!", "steam")]
    [InlineData("COMPUTER.  START   chrome", "chrome")]
    [InlineData("run notepad++", "notepad++")]
    [InlineData("fire up the spotify app", "spotify")]
    [InlineData("please open my file explorer", "file explorer")]
    [InlineData("can you open chrome please", "chrome")]
    [InlineData("could you open vs code for me", "vs code")]
    [InlineData("open “Discord”", "discord")]
    public void Launch_commands_extract_the_app_name(string spoken, string expected)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Launch, cmd.Kind);
        Assert.Equal(expected, cmd.Target);
    }

    [Theory]
    [InlineData("close discord", "discord")]
    [InlineData("quit Spotify", "spotify")]
    [InlineData("computer, kill steam", "steam")]
    [InlineData("stop spotify", "spotify")]
    [InlineData("shut down the chrome app", "chrome")]
    public void Close_commands_extract_the_app_name(string spoken, string expected)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.Close, cmd.Kind);
        Assert.Equal(expected, cmd.Target);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData("computer")]
    [InlineData("Computer!")]
    [InlineData("open")]
    [InlineData("close")]
    [InlineData("please")]
    [InlineData("hey claude")]
    [InlineData("Claude?")]
    public void Empty_or_incomplete_phrases_do_nothing(string? spoken)
    {
        Assert.Equal(CommandKind.None, _parser.Parse(spoken).Kind);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("Yeah.")]
    [InlineData("yes please")]
    [InlineData("computer, do it")]
    [InlineData("OK")]
    public void Yes_variants_confirm(string spoken) =>
        Assert.Equal(CommandKind.Confirm, _parser.Parse(spoken).Kind);

    [Theory]
    [InlineData("no")]
    [InlineData("Nope")]
    [InlineData("cancel")]
    [InlineData("don't")]
    [InlineData("Don’t")] // curly apostrophe from the recognizer
    [InlineData("never mind")]
    [InlineData("stop")] // "stop" alone is a no, "stop spotify" is a close
    public void No_variants_deny(string spoken) =>
        Assert.Equal(CommandKind.Deny, _parser.Parse(spoken).Kind);

    [Theory]
    [InlineData("show dashboard", CommandKind.ShowDashboard)]
    [InlineData("open the dashboard", CommandKind.ShowDashboard)] // not an app called "dashboard"
    [InlineData("hide", CommandKind.HideDashboard)]
    [InlineData("computer minimize", CommandKind.HideDashboard)]
    [InlineData("new conversation", CommandKind.NewConversation)]
    [InlineData("start over", CommandKind.NewConversation)] // not "start" + app "over"
    public void Built_in_commands(string spoken, CommandKind expected) =>
        Assert.Equal(expected, _parser.Parse(spoken).Kind);

    [Theory]
    [InlineData("Hey Claude, how do I take a screenshot?", "how do I take a screenshot?")]
    [InlineData("claude what's the weather like", "what's the weather like")]
    [InlineData("OK Claude: open whatever I use for music", "open whatever I use for music")]
    [InlineData("Computer, hey Claude, tell me a joke", "tell me a joke")]
    public void Claude_prefix_sends_the_original_wording(string spoken, string expected)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.AskClaude, cmd.Kind);
        Assert.Equal(expected, cmd.Text);
    }

    [Theory]
    [InlineData("Computer, which app edits video?", "which app edits video?")]
    [InlineData("tell me a joke", "tell me a joke")]
    [InlineData("computer, how far away is the moon", "how far away is the moon")]
    public void Unknown_phrases_fall_back_to_Claude(string spoken, string expected)
    {
        var cmd = _parser.Parse(spoken);
        Assert.Equal(CommandKind.AskClaude, cmd.Kind);
        Assert.Equal(expected, cmd.Text);
    }

    [Fact]
    public void Wake_word_inside_a_sentence_is_not_stripped()
    {
        var cmd = _parser.Parse("open computer management");
        Assert.Equal(CommandKind.Launch, cmd.Kind);
        Assert.Equal("computer management", cmd.Target);
    }

    [Fact]
    public void Words_that_only_start_with_a_verb_are_not_commands()
    {
        // "opener" starts with "open" but is not the verb.
        Assert.Equal(CommandKind.AskClaude, _parser.Parse("opener settings").Kind);
    }

    [Fact]
    public void Multi_word_wake_word_works()
    {
        var parser = new CommandParser("hey dash");
        var cmd = parser.Parse("Hey dash, open chrome");
        Assert.Equal(CommandKind.Launch, cmd.Kind);
        Assert.Equal("chrome", cmd.Target);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    [InlineData("Claude")]
    public void Invalid_wake_words_are_rejected(string wake) =>
        Assert.Throws<ArgumentException>(() => new CommandParser(wake));

    [Fact]
    public void Very_long_input_does_not_throw()
    {
        var text = "open " + string.Concat(Enumerable.Repeat("spotify ", 5000));
        var cmd = _parser.Parse(text);
        Assert.Equal(CommandKind.Launch, cmd.Kind);
    }
}
