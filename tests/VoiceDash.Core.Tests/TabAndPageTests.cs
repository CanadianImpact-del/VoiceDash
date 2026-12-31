using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TabAndPageTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Theory]
    [InlineData("Dwayne, next tab.", "next")]
    [InlineData("go to the next tab", "next")]
    [InlineData("switch tabs", "next")]
    [InlineData("previous tab", "previous")]
    [InlineData("go back a tab", "previous")]
    [InlineData("go to tab 3", "3")]
    [InlineData("switch to tab number two", "2")]
    [InlineData("open the second tab", "2")]
    [InlineData("go to the first tab", "1")]
    [InlineData("last tab", "last")]
    [InlineData("go to the YouTube tab", "youtube")]
    [InlineData("switch to the Google Earth tab", "google earth")]
    [InlineData("switch to my email tab", "email")]
    [InlineData("switch to reddit", "reddit")]
    [InlineData("show me the weather tab", "weather")]
    public void Switching_tabs(string text, string target) =>
        Assert.Equal(new VoiceCommand(CommandKind.SwitchTab, target), Parser.Parse(text));

    [Fact]
    public void A_browser_can_be_named() =>
        Assert.Equal(new VoiceCommand(CommandKind.SwitchTab, "next", Browser: "Chrome"), Parser.Parse("next tab in chrome"));

    [Theory]
    [InlineData("go to youtube", CommandKind.OpenWebsite)]       // no "tab": the website
    [InlineData("open a new tab", CommandKind.NewTab)]
    [InlineData("close this tab", CommandKind.CloseTab)]
    [InlineData("switch to chrome", CommandKind.Launch)]         // a browser, not a tab
    public void Not_tab_switching(string text, CommandKind kind) => Assert.Equal(kind, Parser.Parse(text).Kind);

    [Theory]
    [InlineData("what tabs are open")]
    [InlineData("which tabs do I have open?")]
    [InlineData("list my tabs")]
    [InlineData("read my tabs")]
    public void Listing_tabs(string text) => Assert.Equal(new VoiceCommand(CommandKind.ListTabs), Parser.Parse(text));

    [Theory]
    [InlineData("how many tabs do I have open?", null)]
    [InlineData("how many tabs are open", null)]
    [InlineData("how many tabs do I have", null)]
    [InlineData("how many tabs", null)]
    [InlineData("count my tabs", null)]
    [InlineData("Dwayne, how many tabs do I have open on Microsoft Edge?", "Edge")]
    [InlineData("how many tabs are open in chrome", "Chrome")]
    public void Counting_tabs(string text, string? browser) =>
        Assert.Equal(new VoiceCommand(CommandKind.ListTabs, Text: "count", Browser: browser), Parser.Parse(text));

    [Theory]
    [InlineData("Dwayne, summarize this page.", "summarize this page")]
    [InlineData("what is this website about?", "what is this website about?")]
    [InlineData("What's the price on this page?", "What's the price on this page?")]
    [InlineData("read this article to me", "read this article to me")]
    [InlineData("according to this site, when does the store close?", "according to this site, when does the store close?")]
    public void Questions_about_the_page(string text, string question) =>
        Assert.Equal(new VoiceCommand(CommandKind.AskPage, Text: question), Parser.Parse(text));

    [Theory]
    [InlineData("scroll down", "down")]
    [InlineData("page up", "up")]
    [InlineData("scroll up", "up")]
    [InlineData("go to the top of the page", "top")]
    [InlineData("scroll to the bottom", "bottom")]
    [InlineData("back to top", "top")]
    [InlineData("go to the end", "bottom")]
    [InlineData("Dwayne, on the current tab, scroll down.", "down")]
    [InlineData("on this page scroll up", "up")]
    public void Scrolling(string text, string direction) =>
        Assert.Equal(new VoiceCommand(CommandKind.Scroll, direction), Parser.Parse(text));

    [Theory]
    [InlineData("Dwayne, scroll down a bit.", "down", "small")]
    [InlineData("scroll up a little", "up", "small")]
    [InlineData("scroll down a lot", "down", "large")]
    [InlineData("scroll way down", "down", "large")]
    [InlineData("scroll a little bit up", "up", "small")]
    public void Scrolling_by_amount(string text, string direction, string amount) =>
        Assert.Equal(new VoiceCommand(CommandKind.Scroll, direction, Text: amount), Parser.Parse(text));

    [Fact]
    public void On_the_current_tab_then_a_command_is_just_that_command() =>
        Assert.Equal(new VoiceCommand(CommandKind.Scroll, "down"), Assert.Single(Parser.ParseAll("Dwayne, on the current tab, scroll down.")));

    [Fact]
    public void On_this_page_questions_are_still_questions() =>
        Assert.Equal(CommandKind.AskPage, Parser.Parse("on this page, what's the price?").Kind);

    [Theory]
    [InlineData("what does this page say", true)]
    [InlineData("Hey Claude, summarize this article", true)]
    [InlineData("close this tab", false)]
    [InlineData("close this tab in edge", false)]
    [InlineData("tell me a joke", false)]
    public void Spotting_questions_about_the_page(string text, bool about) => Assert.Equal(about, CommandParser.IsAboutPage(text));

    [Fact]
    public void Page_questions_can_follow_opening_a_site()
    {
        var c = Parser.ParseAll("Dwayne, go to wikipedia and summarize the page").ToArray();
        Assert.Equal([CommandKind.OpenWebsite, CommandKind.AskPage], c.Select(x => x.Kind));
    }
}

public class PageTextTests
{
    [Fact]
    public void Keeps_the_words_and_drops_scripts_menus_and_footers()
    {
        var html = """
            <html><head><title>Best Pancakes &amp; Syrup</title>
            <meta name="description" content="A simple pancake recipe.">
            <script>var tracking = "do not read";</script><style>body{color:red}</style></head>
            <body><nav><a href="/">Home</a> <a href="/menu">Menu</a></nav>
            <h1>Pancakes</h1><p>Mix 2 cups of flour<br>with 2 eggs.</p>
            <ul><li>Flour</li><li>Eggs</li></ul>
            <!-- a comment -->
            <footer>Copyright 2026</footer></body></html>
            """;
        var (title, text) = PageText.Extract(html);
        Assert.Equal("Best Pancakes & Syrup", title);
        Assert.Contains("A simple pancake recipe.", text);
        Assert.Contains("Pancakes", text);
        Assert.Contains("Mix 2 cups of flour\nwith 2 eggs.", text);
        Assert.Contains("• Flour", text);
        foreach (var gone in new[] { "tracking", "color:red", "Home", "Copyright", "a comment", "<" })
            Assert.DoesNotContain(gone, text);
    }

    [Fact]
    public void Prefers_the_article_when_the_page_marks_it()
    {
        var article = string.Join(" ", Enumerable.Repeat("The real story text.", 20));
        var html = $"<body><div>Sign up for our newsletter!</div><article><p>{article}</p></article><div>Related links</div></body>";
        var (_, text) = PageText.Extract(html);
        Assert.StartsWith("The real story text.", text);
        Assert.DoesNotContain("newsletter", text);
    }

    [Fact]
    public void Prefers_the_whole_page_when_the_marked_part_is_almost_empty()
    {
        var (_, text) = PageText.Extract($"<div>Before</div><main>{new string('\n', 500)}Loading{new string(' ', 500)}</main><div>After</div>");
        Assert.Equal("Before\nLoading After", text);
    }

    [Fact]
    public void Several_marked_parts_belong_together()
    {
        var some = new string('a', 150);
        Assert.Equal($"{some}\nbetween {some}", PageText.Extract($"x<article>{some}</article> between <article>{some}</article>y<article>").Text);
        Assert.Equal(new string('b', 201), PageText.Extract($"x<main>never closed<article>{new string('b', 201)}</article>y").Text);
    }

    [Fact]
    public void What_isnt_text_doesnt_get_in()
    {
        var (title, text) = PageText.Extract("""
            <svg><title>Icon</title></svg><title>One
              &gt; two</title><title>Three</title><META content='About "this" page' property="OG:description"><meta name="description" content="Not this one">
            <p data-page='{"html":"<b>hidden</b>"}'>Words <span title="a > b">and&nbsp;&nbsp;more</span></p>
            <li></li><li>&nbsp;</li><li>Only one item</li><nav>5 < 6
            """);
        Assert.Equal("One > two", title);
        Assert.Equal("About \"this\" page\nThree\nWords and more\n• Only one item\n5 < 6", text);
        Assert.Equal("About this.", PageText.Extract("<meta name=description content='About this.'><p>About this.</p>").Text);
        Assert.Equal(1000, PageText.Extract($"<title>{new string('t', 5000)}</title>").Title.Length);
    }

    [Fact]
    public void Long_pages_are_cut()
    {
        var html = "<p>" + new string('a', PageText.MaxChars * 2) + "</p>";
        var (_, text) = PageText.Extract(html);
        Assert.True(text.Length < PageText.MaxChars + 100);
        Assert.EndsWith("this is the first part.]", text);
    }

    [Theory]
    [InlineData("YouTube - Memory usage - 312 MB", "YouTube")]
    [InlineData("Google Earth - High memory usage - 1,017 MB", "Google Earth")]
    [InlineData("Inbox (3)", "Inbox (3)")]
    public void Tab_titles_lose_the_browsers_extras(string name, string title) => Assert.Equal(title, PageText.TabTitle(name));

    [Theory]
    [InlineData("YouTube and 4 more pages - Personal - Microsoft\u200b Edge", "YouTube")]
    [InlineData("Inbox (3) - Google Chrome", "Inbox (3)")]
    [InlineData("Pancakes - Recipes - Mozilla Firefox", "Pancakes - Recipes")]
    [InlineData("Notepad", "Notepad")]
    public void Page_title_from_the_window_title(string window, string title) => Assert.Equal(title, PageText.PageTitle(window));

    [Theory]
    [InlineData("youtube", 1)]
    [InlineData("google earth", 2)]
    [InlineData("the earth", 2)]
    [InlineData("you tube", 1)]     // spoken apart, written together
    [InlineData("news", -1)]        // nothing matches: don't guess
    [InlineData("tab", -1)]
    public void Finding_a_tab_by_name(string spoken, int index) =>
        Assert.Equal(index, PageText.BestTab(["New tab", "Funny cats - YouTube", "Google Earth", "DuckDuckGo"], spoken));
}
