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
    public void Not_too_many_and_none_is_an_answer()
    {
        Assert.Equal(NewsFeed.Most, NewsFeed.Read(Feed(string.Concat(Enumerable.Range(1, 30).Select(i => Item($"Story {i}", ""))))).Data!.Count);
        Assert.Equal(FactStatus.NothingFound, NewsFeed.Read(Feed("")).Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<rss><channel>")]
    [InlineData("<html><body>Sign in</body></html>")]
    [InlineData("<!DOCTYPE rss [<!ENTITY x SYSTEM \"file:///c:/x\">]><rss><channel><item><title>&x;</title></item></channel></rss>")]
    public void What_isnt_a_feed_couldnt_be_checked(string text) => Assert.Equal(FactStatus.CouldNotCheck, NewsFeed.Read(text).Status);
}
