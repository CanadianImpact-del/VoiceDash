using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class SearchBoxTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Theory]
    [InlineData("Dwayne, search Wikipedia for pirates.", "pirates", "wikipedia")]
    [InlineData("search for cat videos on youtube", "cat videos", "youtube")]
    [InlineData("look up usb cables on amazon", "usb cables", "amazon")]
    [InlineData("go to reddit and search for gaming laptops", "gaming laptops", "reddit")]
    public void Searching_a_named_site(string text, string words, string site) =>
        Assert.Equal(new VoiceCommand(CommandKind.SiteSearch, words, Text: site), Assert.Single(Parser.ParseAll(text)));

    [Theory]
    [InlineData("in the search bar type pirates", "pirates")]
    [InlineData("type black holes in the search box", "black holes")]
    [InlineData("search this site for opening hours", "opening hours")]
    [InlineData("search for treasure on this website", "treasure")]
    [InlineData("use the search bar to find moon landing", "moon landing")]
    public void Searching_the_site_youre_on(string text, string words) =>
        Assert.Equal(new VoiceCommand(CommandKind.SiteSearch, words), Parser.Parse(text));

    [Theory]
    [InlineData("search for pirates on this page", CommandKind.FindInPage)]   // "page": find it on the page
    [InlineData("search for blender on microsoft store", CommandKind.StoreSearch)]
    [InlineData("search for pancakes", CommandKind.Search)]
    [InlineData("look up cheap flights on edge", CommandKind.Search)]          // a browser, not a site
    public void Other_searches_stay_what_they_were(string text, CommandKind kind) => Assert.Equal(kind, Parser.Parse(text).Kind);

    [Theory]
    [InlineData("Dwayne, type Hello, my name is Sam.", "Hello, my name is Sam", null)]
    [InlineData("type pirates and press enter", "pirates", "enter")]
    [InlineData("Type \"Black holes\" and search.", "Black holes", "enter")]
    [InlineData("type out see you at 5 pm, then press enter", "see you at 5 pm", "enter")]
    public void Typing(string text, string words, string? enter) =>
        Assert.Equal(new VoiceCommand(CommandKind.TypeText, words, Text: enter), Assert.Single(Parser.ParseAll(text)));

    [Fact]
    public void Write_me_a_poem_is_still_for_claude() =>
        Assert.Equal(CommandKind.AskClaude, Parser.Parse("write me a poem about the sea").Kind);

    [Theory]
    [InlineData("press enter", "enter")]
    [InlineData("hit the return key", "enter")]
    [InlineData("press escape", "escape")]
    [InlineData("press tab", "tab")]
    [InlineData("press the down arrow", "down")]
    public void Pressing_keys(string text, string key) => Assert.Equal(new VoiceCommand(CommandKind.PressKey, key), Parser.Parse(text));

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Moon", "https://en.wikipedia.org/w/index.php?search=black%20holes")]
    [InlineData("https://fr.wikipedia.org/", "https://fr.wikipedia.org/w/index.php?search=black%20holes")]
    [InlineData("https://www.youtube.com/watch?v=x", "https://www.youtube.com/results?search_query=black%20holes")]
    [InlineData("https://www.amazon.ca/", "https://www.amazon.ca/s?k=black%20holes")]
    [InlineData("https://www.ebay.com/", "https://www.ebay.com/sch/i.html?_nkw=black%20holes")]
    public void Known_sites(string page, string expected) =>
        Assert.Equal(expected, SiteSearch.ForKnownSite(new Uri(page), "black holes")!.AbsoluteUri);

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

    [Theory]
    [InlineData("<form method=\"post\" action=\"/s\"><input type=\"search\" name=\"q\"></form>")]  // posting could change something
    [InlineData("<form action=\"/sub\"><input type=\"email\" name=\"email\"></form>")]               // a newsletter box, not search
    [InlineData("<div>No forms here</div>")]
    public void No_usable_search_form(string html) => Assert.Null(SiteSearch.FromPageForm(html, new Uri("https://a.example/"), "x"));
}
