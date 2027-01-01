using System.Text;

namespace VoiceDash.Core.Tests;

public class HtmlReaderTests
{
    /// <summary>The text of a page with the name of each tag in brackets.</summary>
    private static string Read(string html, params string[] without)
    {
        var seen = new StringBuilder();
        for (var page = new HtmlReader(html, without); page.Next();) seen.Append(page.Text).Append(page.Tag.Length > 0 ? $"[{page.Tag}]" : "");
        return seen.ToString();
    }

    [Fact]
    public void Sees_what_a_browser_sees() => Each(
    [
        ("<a title=\"x > y\" href = '/a>b'>link</a>", "[a]link[/a]"),
        ("<a title=it's>link</a> it's", "[a]link[/a] it's"), // this one starts nothing
        ("a<!-- <p> -- > \" -->b<!-->c<!--->d", "abcd"),
        ("<script a='>'>if (a<b) x('<p>')</script>y<style>p>a{}</STYLE>z", "[script][/script]y[style][/style]z"),
        // What never ends takes the rest of the page with it.
        ("one<a href=\"x>two</a>", "one"),
        ("one<!-- two", "one"),
        ("one<script>two</p>", "one[script]")
    ], (html, expected) => Assert.Equal(expected, Read(html)));

    [Fact]
    public void Leaves_out_whole_elements() => Each(
    [
        ("a<nav>b<!-- </nav> --><a title='</nav>'><script>'</nav>'</script><nav>c</NAV>d", "a[/nav]d"),
        ("a<nav>b<aside>c</nav>d</aside>e<aside>f</aside>", "a[/nav]d[/aside]e[/aside]")
    ], (html, expected) => Assert.Equal(expected, Read(html, "nav", "aside")));

    [Fact]
    public void Reads_attributes_as_a_browser_does()
    {
        var page = new HtmlReader("<input NAME=q value = \"a &amp; b > c\"data-x='1' checked =x= disabled/name=no =y empty= >");
        Assert.True(page.Next());
        Assert.Equal(new Dictionary<string, string> { ["NAME"] = "q", ["value"] = "a & b > c", ["data-x"] = "1", ["checked"] = "x=", ["disabled"] = "", ["=y"] = "", ["empty"] = "" }, page.Attributes());
        Assert.Equal("q", page.Attributes()["name"]);
        Assert.False(page.Next());
    }

    private static string[] Nasty =>
        ["<!--", "<", "<a", "</a", "<meta ", "<br", "<li", "<title>", "<script>", "<main>", "<form>", "<input name=q>", "<nav>", "<nav><form><svg>", "<a b=\"", "<a b='>", "a=\"", "\n•", "&", "<li>", "<b>a", "<script type=application/ld+json>", "<h1>See also</h1>"];

    /// <summary>Patterns that searched the rest of the page again for every tag needed minutes for some of these.</summary>
    [Fact]
    public void A_page_made_to_be_slow_is_quick() => Each(Nasty, piece =>
    {
        var many = string.Concat(Enumerable.Repeat(piece, 1_000_000 / piece.Length));
        foreach (var html in new[] { many, $"<nav><form><p title=\"{many}", piece + new string(' ', many.Length) })
            foreach (var read in new Action[] { () => PageText.Extract(html), () => SiteSearch.FromPageForm(html, new Uri("https://a.test/"), "x"), () => LookUp.ArticleText(html), () => ArticleText.Read(html) })
            {
                var took = Speed.OfProcessor(read);
                Assert.True(took.TotalSeconds < 1, $"{took.TotalMilliseconds} ms"); // it's about 50
            }
    });
}
