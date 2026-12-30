using System.Diagnostics;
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

    [Theory]
    [InlineData("<P>One <b>two</B></p >three", "[p]One [b]two[/b][/p]three")]
    [InlineData("a<br/>b<BR\n/ >c<h1>", "a[br]b[br]c[h1]")]
    [InlineData("5 < 6, 7<8 and </>x<", "5 < 6, 7<8 and [/]x<")]
    [InlineData("<a title=\"x > y\" href = '/a>b'>link</a>", "[a]link[/a]")]
    [InlineData("<a title=it's>link</a> it's", "[a]link[/a] it's")] // this one starts nothing
    [InlineData("a<!-- <p> -- > \" -->b<!-->c<!--->d", "abcd")]
    [InlineData("<!DOCTYPE html><?xml version=\"1.0\"?>x", "[!doctype][?xml]x")]
    [InlineData("<script a='>'>if (a<b) x('<p>')</script>y<style>p>a{}</STYLE>z", "[script][/script]y[style][/style]z")]
    // What never ends takes the rest of the page with it.
    [InlineData("one<a href=\"x>two</a>", "one")]
    [InlineData("one<a href=", "one")]
    [InlineData("one<a", "one")]
    [InlineData("one<!-- two", "one")]
    [InlineData("one<script>two</p>", "one[script]")]
    [InlineData("", "")]
    public void Sees_what_a_browser_sees(string html, string expected) => Assert.Equal(expected, Read(html));

    [Theory]
    [InlineData("a<nav>b<p>c</p></nav>d", "a[/nav]d")]
    [InlineData("a<nav>b<!-- </nav> --><a title='</nav>'><script>'</nav>'</script><nav>c</NAV>d", "a[/nav]d")]
    [InlineData("a<nav>b</nav>c<nav>d<p>", "a[/nav]c[nav]d[p]")] // never closed, so it stays
    [InlineData("a<nav-bar>b</nav-bar>c</nav>d", "a[nav-bar]b[/nav-bar]c[/nav]d")]
    [InlineData("a<nav>b<aside>c</nav>d</aside>e<aside>f</aside>", "a[/nav]d[/aside]e[/aside]")]
    public void Leaves_out_whole_elements(string html, string expected) => Assert.Equal(expected, Read(html, "nav", "aside"));

    [Fact]
    public void Reads_attributes_as_a_browser_does()
    {
        var page = new HtmlReader("<input NAME=q value = \"a &amp; b > c\"data-x='1' checked =x= disabled/name=no =y empty= >");
        Assert.True(page.Next());
        Assert.Equal(new Dictionary<string, string> { ["NAME"] = "q", ["value"] = "a & b > c", ["data-x"] = "1", ["checked"] = "x=", ["disabled"] = "", ["=y"] = "", ["empty"] = "" }, page.Attributes());
        Assert.Equal("q", page.Attributes()["name"]);
        Assert.False(page.Next());
    }

    public static TheoryData<string> Nasty =>
        ["<!--", "<", "<a", "</a", "<meta ", "<br", "<li", "<title>", "<script>", "<main>", "<form>", "<input name=q>", "<nav>", "<nav><form><svg>", "<a b=\"", "<a b='>", "a=\"", "\n•", "&", "<li>"];

    /// <summary>Patterns that searched the rest of the page again for every tag needed minutes for some of these.</summary>
    [Theory]
    [MemberData(nameof(Nasty))]
    public void A_page_made_to_be_slow_is_quick(string piece)
    {
        var many = string.Concat(Enumerable.Repeat(piece, 1_000_000 / piece.Length));
        foreach (var html in new[] { many, $"<nav><form><p title=\"{many}", piece + new string(' ', many.Length) })
            foreach (var read in new Action[] { () => PageText.Extract(html), () => SiteSearch.FromPageForm(html, new Uri("https://a.test/"), "x"), () => LookUp.ArticleText(html) })
            {
                var clock = Stopwatch.StartNew();
                read();
                Assert.True(clock.ElapsedMilliseconds < 3000, $"{clock.ElapsedMilliseconds} ms"); // it's about 50
            }
    }
}
