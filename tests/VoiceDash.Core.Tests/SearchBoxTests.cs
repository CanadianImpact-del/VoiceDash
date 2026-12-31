using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SearchBoxTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void Searching_a_named_site() => Each(
    [
        ("Dwayne, search Wikipedia for pirates.", "pirates", "wikipedia"),
        ("go to reddit and search for gaming laptops", "gaming laptops", "reddit")
    ], (text, words, site) => Assert.Equal(new VoiceCommand(CommandKind.SiteSearch, words, Text: site), Assert.Single(Parser.ParseAll(text))));

    [Fact]
    public void Searching_the_site_youre_on() => Each(
    [
        ("in the search bar type pirates", "pirates"), ("search this site for opening hours", "opening hours")
    ], (text, words) => Assert.Equal(new VoiceCommand(CommandKind.SiteSearch, words), Parser.Parse(text)));

    [Fact]
    public void Other_searches_stay_what_they_were() => Each(
    [
        ("search for pirates on this page", CommandKind.FindInPage), // "page": find it on the page
        ("search for pancakes", CommandKind.Search)
    ], (text, kind) => Assert.Equal(kind, Parser.Parse(text).Kind));

    [Fact]
    public void Typing() => Each<string, string, string?>(
    [
        ("Dwayne, type Hello, my name is Sam.", "Hello, my name is Sam", null), ("type pirates and press enter", "pirates", "enter"),
        ("type out see you at 5 pm, then press enter", "see you at 5 pm", "enter")
    ], (text, words, enter) => Assert.Equal(new VoiceCommand(CommandKind.TypeText, words, Text: enter), Assert.Single(Parser.ParseAll(text))));

    [Fact]
    public void Write_me_a_poem_is_still_for_claude() =>
        Assert.Equal(CommandKind.AskClaude, Parser.Parse("write me a poem about the sea").Kind);

    [Fact]
    public void Pressing_keys() => Each([("hit the return key", "enter"), ("press the down arrow", "down")], (text, key) =>
        Assert.Equal(new VoiceCommand(CommandKind.PressKey, key), Parser.Parse(text)));

    [Fact]
    public void Known_sites() => Each(
    [
        ("https://en.wikipedia.org/wiki/Moon", "https://en.wikipedia.org/w/index.php?search=black%20holes"),
        ("https://www.youtube.com/watch?v=x", "https://www.youtube.com/results?search_query=black%20holes")
    ], (page, expected) => Assert.Equal(expected, SiteSearch.ForKnownSite(new Uri(page), "black holes")!.AbsoluteUri));

    [Fact]
    public void Unknown_sites_have_no_template() => Assert.Null(SiteSearch.ForKnownSite(new Uri("https://example.com"), "x"));

    [Fact]
    public void Reads_the_search_form_on_any_page()
    {
        var html = """
            <form action="/login" method="post"><input name="user" type="text"></form>
            <form id="site-search" action="/find" method="get">
              <input type="hidden" name="lang" value="en">
              <input type="search" name="term" placeholder="Search recipes">
              <button>Go</button>
            </form>
            """;
        var url = SiteSearch.FromPageForm(html, new Uri("https://recipes.example/cakes/chocolate"), "lemon pie");
        Assert.Equal("https://recipes.example/find?lang=en&term=lemon%20pie", url!.AbsoluteUri);
    }

    [Fact]
    public void Reads_forms_as_a_browser_does()
    {
        var url = SiteSearch.FromPageForm("<!-- <form action=/old><input name=q></form> --><script>'<form action=/template><input name=q></form>'</script>" +
            "<form data-a='x>y' action=/find?a=1&amp;b=2><form action=/inner><input name=lang type=hidden value='&eacute;'><input name=q></form><input name=search>", new Uri("https://a.example/"), "tea & milk");
        Assert.Equal("https://a.example/find?lang=%C3%A9&q=tea%20%26%20milk", url!.AbsoluteUri);
    }

    [Fact]
    public void A_form_with_more_than_a_search_box_needs_is_left_alone()
    {
        static Uri? For(string value, int count = 1) => SiteSearch.FromPageForm(
            $"<form>{string.Concat(Enumerable.Repeat($"<input type=hidden name=a value={value}>", count))}<input name=q></form>", new Uri("https://a.example/"), "x");
        Assert.NotNull(For(new string('v', 3000)));
        Assert.Null(For(new string('v', 5000)));
        Assert.NotNull(For("v", 199));
        Assert.Null(For("v", 200));
    }

    [Fact]
    public void A_form_with_no_action_goes_to_the_same_page()
    {
        var url = SiteSearch.FromPageForm("<form><input name=\"q\" type=\"text\"></form>", new Uri("https://shop.example/search?old=1"), "socks");
        Assert.Equal("https://shop.example/search?q=socks", url!.AbsoluteUri);
    }

    [Fact]
    public void No_usable_search_form() => Each(
    [
        "<form method=\"post\" action=\"/s\"><input type=\"search\" name=\"q\"></form>", // posting could change something
        "<form action=\"/sub\"><input type=\"email\" name=\"email\"></form>", // a newsletter box, not search
        "<div>No forms here</div>"
    ], html => Assert.Null(SiteSearch.FromPageForm(html, new Uri("https://a.example/"), "x")));
}
