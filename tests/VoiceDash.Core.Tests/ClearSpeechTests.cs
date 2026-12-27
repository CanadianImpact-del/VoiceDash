using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class ClearSpeechTests
{
    [Theory]
    [InlineData("It's 2:30 PM.", "It's two thirty PM.")]
    [InlineData("It's 4:05 AM.", "It's four oh five AM.")]
    [InlineData("It's 3:00 PM.", "It's three PM.")]
    [InlineData("Okay, 4 PM: call Sam.", "Okay, four PM: call Sam.")]
    [InlineData("At 16:45 it closes.", "At sixteen forty five it closes.")]
    [InlineData("Today is Sunday, December 27, 2026.", "Today is Sunday, December twenty seventh, twenty twenty six.")]
    [InlineData("on 2026-03-02", "on March second, twenty twenty six")]
    [InlineData("since Jan 3", "since January third")]
    [InlineData("It's -5°C, feeling like −12°C.", "It's minus five degrees Celsius, feeling like minus twelve degrees Celsius.")]
    [InlineData("A high of 72 °F", "A high of seventy two degrees Fahrenheit")]
    [InlineData("a 45% chance", "a forty five percent chance")]
    [InlineData("It costs $1,299.99.", "It costs one thousand two hundred ninety nine dollars and ninety nine cents.")]
    [InlineData("$1", "one dollar")]
    [InlineData("$0.50", "fifty cents")]
    [InlineData("about €3.5 million", "about three point five million euros")]
    [InlineData("a $40B deal", "a forty billion dollars deal")]
    [InlineData("VoiceDash v1.2.0", "VoiceDash version one point two point zero")]
    [InlineData("version 10.0.100 is out", "version ten point zero point one hundred is out")]
    [InlineData("384,400 km away", "three hundred eighty four thousand four hundred kilometers away")]
    [InlineData("16 GB of memory at 3.2GHz", "sixteen gigabytes of memory at three point two gigahertz")]
    [InlineData("1 kg", "one kilogram")]
    [InlineData("100 km/h", "one hundred kilometers per hour")]
    [InlineData("5-10 minutes", "five to ten minutes")]
    [InlineData("the 21st century, the 3rd time", "the twenty first century, the third time")]
    [InlineData("in 1969 and 2005", "in nineteen sixty nine and two thousand five")]
    [InlineData("it used 2000 tokens", "it used two thousand tokens")]
    [InlineData("code 0042", "code zero zero four two")]
    [InlineData("cats, dogs, etc. are pets, e.g. cats", "cats, dogs, et cetera are pets, for example, cats")]
    [InlineData("Dr. Smith vs. Mr. Jones", "Doctor Smith versus Mister Jones")]
    [InlineData("~5 things & more", "about five things and more")]
    [InlineData("a 1920 x 1080 screen", "a nineteen twenty by one thousand eighty screen")]
    [InlineData("Nothing to change here.", "Nothing to change here.")]
    [InlineData("I'm at home, I am.", "I'm at home, I am.")]
    [InlineData("1,000,000", "one million")]
    public void Written_out(string text, string spoken) => Assert.Equal(spoken, ClearSpeech.Expand(text));

    [Fact]
    public void Own_pronunciations()
    {
        var own = ClearSpeech.ReadPronunciations(["Siobhan = Shi vawn", "", "no sound", "= nothing", "GIF = jif"]);
        Assert.Equal(2, own.Count);
        Assert.Equal("Shi vawn sent a jif, not a gift.", ClearSpeech.Expand("Siobhan sent a gif, not a gift.", own));
    }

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
