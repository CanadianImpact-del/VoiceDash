using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class LocalCoderParserPhraseTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Theory]
    [InlineData("what's on my clipboard")]
    [InlineData("What’s on the clipboard?")]
    [InlineData("whats in my clipboard")]
    [InlineData("what is in the clipboard")]
    [InlineData("what's on clipboard")]
    [InlineData("read my clipboard")]
    [InlineData("Dwayne, please read the clipboard.")]
    [InlineData("read clipboard")]
    [InlineData("Dwayne, what did I copy?")]
    public void Reads_the_clipboard(string text) => Assert.Equal(new VoiceCommand(CommandKind.ReadClipboard), Parser.Parse(text));

    [Theory]
    [InlineData("what is a clipboard", CommandKind.AskClaude)]
    [InlineData("read about the clipboard industry", CommandKind.AskClaude)]
    [InlineData("search for my clipboard", CommandKind.Search)]
    [InlineData("search this", CommandKind.Search)]
    [InlineData("hey Claude, read my clipboard", CommandKind.AskClaude)]
    [InlineData("what time is it", CommandKind.Time)]
    public void Other_phrases_keep_their_meaning(string text, CommandKind kind) => Assert.Equal(kind, Parser.Parse(text).Kind);

    [Fact]
    public void Works_as_one_of_several_commands() =>
        Assert.Equal([CommandKind.Launch, CommandKind.ReadClipboard], Parser.ParseAll("open notepad and read my clipboard").Select(c => c.Kind));
}
