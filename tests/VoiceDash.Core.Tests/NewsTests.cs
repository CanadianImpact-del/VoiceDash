namespace VoiceDash.Core.Tests;

public class NewsTests
{
    private static string Feed(string items) => $"<?xml version=\"1.0\"?><rss version=\"2.0\"><channel><title>CBC</title>{items}</channel></rss>";
    private static string Item(string title, string link) => $"<item><title><![CDATA[{title}]]></title><link>{link}</link></item>";

    [Fact]
    public void Reads_titles_and_only_CBCs_own_links()
    {
        var news = NewsFeed.Read(Feed(Item(" Snow\n in  Ottawa ", "https://www.cbc.ca/news/a-(b)?cmp=rss") + Item("Two", "https://cbc.ca.evil.test/x") +
            Item("Three", "http://www.cbc.ca/x") + Item("Four", "https://evilcbc.ca/x") + Item("", "https://www.cbc.ca/x")));
        Assert.Equal(FactStatus.Found, news.Status);
        Assert.Equal([new("Snow in Ottawa", "https://www.cbc.ca/news/a-%28b%29"), new("Two", ""), new("Three", ""), new("Four", "")], news.Data!);
    }

    [Fact]
    public void Reads_what_goes_with_a_title()
    {
        static Headline Read(string more) => NewsFeed.Read(Feed($"<item><title>Snow</title><link>https://www.cbc.ca/a</link>{more}</item>")).Data!.Single();
        Assert.Equal(new("Snow", "https://www.cbc.ca/a", "It snowed & snowed.", new(2026, 12, 30, 9, 1, 15, TimeSpan.Zero), new("https://i.cbc.ca/a.jpg?im=Resize=620&b=1")),
            Read($"<pubDate>Wed, 30 Dec 2026 04:01:15 EST</pubDate><description><![CDATA[<img src='https://i.cbc.ca/a.jpg?im=Resize=620&amp;b=1' alt='{new string('x', 400)}'/><p>It snowed &amp; snowed.</p>]]></description>"));
        Assert.Equal(new("Snow", "https://www.cbc.ca/a"), Read("<pubDate>yesterday</pubDate><description><![CDATA[<img src='https://evil.test/a.jpg'/>]]></description>"));
    }

    private static readonly CommandParser Parser = new("Dwayne");

    [Fact]
    public void Asking_for_it() => Each(
    [
        ("Dwayne, what's in the news?", null), ("what's the news today", null), ("show me the headlines", null), ("read me the latest news", null), ("any news", null), ("the news", null),
        ("what are today's top stories", null), ("give me the news from CBC", null), ("what's happening in the world", null),
        ("any news about the ferry", "the ferry"), ("search for news about the Blue Jays", "the blue jays"), ("show me the latest on the election", "the election"), ("what's the news in Toronto today", "toronto"),
    ], (said, about) => Assert.Equal(new VoiceCommand(CommandKind.News, about), Assert.Single(Parser.ParseAll(said))));

    [Fact]
    public void And_what_is_something_else() => Each(
        ["any news about my build", "is there any news about that", "what's new", "open CBC news", "what's the latest version of Blender", "what's happening", "good news", "turn off the news"],
        said => Assert.DoesNotContain(Parser.ParseAll(said), c => c.Kind == CommandKind.News));

    [Fact]
    public void Not_too_many_and_none_is_an_answer()
    {
        Assert.Equal(NewsFeed.Most, NewsFeed.Read(Feed(string.Concat(Enumerable.Range(1, 30).Select(i => Item($"Story {i}", ""))))).Data!.Count);
        Assert.Equal(FactStatus.NothingFound, NewsFeed.Read(Feed("")).Status);
    }

    [Fact]
    public void What_isnt_a_feed_couldnt_be_checked() => Each(
    [
        "", "<!DOCTYPE rss [<!ENTITY x SYSTEM \"file:///c:/x\">]><rss><channel><item><title>&x;</title></item></channel></rss>"
    ], text => Assert.Equal(FactStatus.CouldNotCheck, NewsFeed.Read(text).Status));
}
