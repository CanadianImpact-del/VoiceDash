using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class ClearSpeechTests
{
    [Fact]
    public void Written_out() => Each(
    [
        ("It's 2:30 PM.", "It's two thirty PM."), ("It's 4:05 AM.", "It's four oh five AM."),
        ("Today is Sunday, December 27, 2026.", "Today is Sunday, December twenty seventh, twenty twenty six."),
        ("It's -5°C, feeling like −12°C.", "It's minus five degrees Celsius, feeling like minus twelve degrees Celsius."),
        ("It costs $1,299.99.", "It costs one thousand two hundred ninety nine dollars and ninety nine cents."),
        ("about €3.5 million", "about three point five million euros"),
        ("VoiceDash v1.2.0", "VoiceDash version one point two point zero"),
        ("384,400 km away", "three hundred eighty four thousand four hundred kilometers away"), ("5-10 minutes", "five to ten minutes"),
        ("in 1969 and 2005", "in nineteen sixty nine and two thousand five"),
        ("cats, dogs, etc. are pets, e.g. cats", "cats, dogs, et cetera are pets, for example, cats"),
        ("Dr. Smith vs. Mr. Jones", "Doctor Smith versus Mister Jones")
    ], (text, spoken) => Assert.Equal(spoken, ClearSpeech.Expand(text)));

    [Fact]
    public void Long_sentences_come_in_pieces()
    {
        Assert.Equal(["Short, and done."], ClearSpeech.Pieces("Short, and done."));
        const string text = "The word was grouper, and a grouper is a stout, big mouthed, patient fish, which spends much of its life near the reef.";
        var pieces = ClearSpeech.Pieces(text);
        Assert.Equal(text, string.Join(' ', pieces));
        Assert.True(pieces.Count > 1);
        Assert.All(pieces, p => Assert.InRange(p.Length, 20, 90));
        Assert.Single(ClearSpeech.Pieces(new string('a', 300))); // nowhere to cut
    }
}
