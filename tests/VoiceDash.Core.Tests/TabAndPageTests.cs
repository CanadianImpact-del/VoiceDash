using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TabAndPageTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void Switching_tabs() => Each(
    [
        ("Dwayne, next tab.", "next"), ("go back a tab", "previous"), ("switch to tab number two", "2"),
        ("go to the YouTube tab", "youtube"), ("switch to reddit", "reddit")
    ], (text, target) => Assert.Equal(new VoiceCommand(CommandKind.SwitchTab, target), Parser.Parse(text)));

    [Fact]
    public void A_browser_can_be_named() =>
        Assert.Equal(new VoiceCommand(CommandKind.SwitchTab, "next", Browser: "Chrome"), Parser.Parse("next tab in chrome"));

    [Fact]
    public void Not_tab_switching() => Each(
    [
        ("go to youtube", CommandKind.OpenWebsite), // no "tab": the website
        ("switch to chrome", CommandKind.Launch) // a browser, not a tab
    ], (text, kind) => Assert.Equal(kind, Parser.Parse(text).Kind));

    [Fact]
    public void Listing_tabs() => Each(["what tabs are open", "list my tabs"], text => Assert.Equal(new VoiceCommand(CommandKind.ListTabs), Parser.Parse(text)));

    [Fact]
    public void Counting_tabs() => Each<string, string?>(
    [
        ("how many tabs do I have open?", null), ("Dwayne, how many tabs do I have open on Microsoft Edge?", "Edge")
    ], (text, browser) => Assert.Equal(new VoiceCommand(CommandKind.ListTabs, Text: "count", Browser: browser), Parser.Parse(text)));

    [Fact]
    public void Questions_about_the_page() => Each(
    [
        ("Dwayne, summarize this page.", "summarize this page"),
        ("according to this site, when does the store close?", "according to this site, when does the store close?")
    ], (text, question) => Assert.Equal(new VoiceCommand(CommandKind.AskPage, Text: question), Parser.Parse(text)));

    [Fact]
    public void Scrolling() => Each(
    [
        ("scroll down", "down"), ("go to the top of the page", "top"), ("go to the end", "bottom"),
        ("Dwayne, on the current tab, scroll down.", "down")
    ], (text, direction) => Assert.Equal(new VoiceCommand(CommandKind.Scroll, direction), Parser.Parse(text)));

    [Fact]
    public void Scrolling_by_amount() => Each(
    [
        ("Dwayne, scroll down a bit.", "down", "small"), ("scroll way down", "down", "large")
    ], (text, direction, amount) => Assert.Equal(new VoiceCommand(CommandKind.Scroll, direction, Text: amount), Parser.Parse(text)));

    [Fact]
    public void On_the_current_tab_then_a_command_is_just_that_command() =>
        Assert.Equal(new VoiceCommand(CommandKind.Scroll, "down"), Assert.Single(Parser.ParseAll("Dwayne, on the current tab, scroll down.")));

    [Fact]
    public void On_this_page_questions_are_still_questions() =>
        Assert.Equal(CommandKind.AskPage, Parser.Parse("on this page, what's the price?").Kind);

    [Fact]
    public void Spotting_questions_about_the_page() => Each(
    [
        ("what does this page say", true), ("close this tab in edge", false), ("tell me a joke", false)
    ], (text, about) => Assert.Equal(about, CommandParser.IsAboutPage(text)));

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

    [Fact]
    public void Tab_titles_lose_the_browsers_extras() => Each(
    [
        ("YouTube - Memory usage - 312 MB", "YouTube"), ("Inbox (3)", "Inbox (3)")
    ], (name, title) => Assert.Equal(title, PageText.TabTitle(name)));

    [Fact]
    public void Page_title_from_the_window_title() => Each(
    [
        ("YouTube and 4 more pages - Personal - Microsoft\u200b Edge", "YouTube"), ("Notepad", "Notepad")
    ], (window, title) => Assert.Equal(title, PageText.PageTitle(window)));

    [Fact]
    public void Finding_a_tab_by_name() => Each<string, int>(
    [
        ("google earth", 2),
        ("you tube", 1), // spoken apart, written together
        ("news", -1) // nothing matches: don't guess
    ], (spoken, index) => Assert.Equal(index, PageText.BestTab(["New tab", "Funny cats - YouTube", "Google Earth", "DuckDuckGo"], spoken)));
}
