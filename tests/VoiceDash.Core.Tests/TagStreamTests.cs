using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TagStreamTests
{
    [Theory]
    [InlineData("Opening it now. [[open: Paint]]", "Opening it now.", 1)]
    [InlineData("[[open: Paint]] Done, and [[search: cats | Edge]] too.", " Done, and too.", 2)]
    [InlineData("See [1] and [[not a tag]] here.", "See [1] and [[not a tag]] here.", 0)]
    [InlineData("It ends [[open: Pai", "It ends [[open: Pai", 0)]
    [InlineData("Just [", "Just [", 0)]
    public void Is_the_same_however_the_reply_is_cut_up(string reply, string spoken, int actions)
    {
        for (int size = 1; size <= reply.Length; size++)
        {
            var stream = new TagStream();
            var words = string.Concat(reply.Chunk(size).Select(c => stream.Push(new string(c)))) + stream.Flush();
            Assert.Equal(spoken, words);
            Assert.Equal(actions, stream.Actions.Count);
        }
    }

    [Fact]
    public void Never_holds_words_back_for_long_and_limits_the_actions()
    {
        var stream = new TagStream();
        Assert.Equal("Hello", stream.Push("Hello"));
        stream.Push(" [[open: ");
        Assert.NotEqual("", stream.Push(new string('x', 3000)));
        var many = new TagStream();
        many.Push(string.Concat(Enumerable.Repeat("[[open: Paint]]", 20)));
        Assert.Equal(ActionTags.MaxActions, many.Actions.Count);
    }
}
