using System.Text.Json;

namespace VoiceDash.Core.Tests;

public class WebSearchTests
{
    private static string Pages(string web) => $$$"""{"jsonrpc":"2.0","id":1,"result":{"structuredContent":{"results":{"web":[{{{web}}}]}},"isError":false}}""";
    private static string Pictures(string results) => $$"""{"result_count":9,"results":[{{results}}]}""";

    private const string Door = """{"url":"https://www.example.com/door","title":"Fix a <b>squeaky</b> door &amp; more","description":"In\n two steps.","page_age":"2026-11-20T08:00:00"}""";

    [Fact]
    public void Reads_the_pages_and_leaves_out_what_is_odd()
    {
        WebCard door = new("Fix a squeaky door & more", new("https://www.example.com/door"), "In two steps.", new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero));
        var answer = Pages(Door + "," + Door + """
            ,{"title":"No address"},{"url":"javascript:alert(1)","title":"Code"},{"url":"https://me:pw@b.test/","title":"A password"},{"url":"https://c.test/","title":""},
            {"url":"https://d.test/","title":"Without a summary","snippets":["From the page."]}
            """);
        Assert.Equal([door, new("Without a summary", new("https://d.test/"), "From the page.")], WebSearch.ReadPages(answer).Data!);
        Assert.Equal([door], WebSearch.ReadPages($"event: message\ndata: {Pages(Door)}\n\n").Data!); // as a stream
        Assert.Equal(FactStatus.NothingFound, WebSearch.ReadPages(Pages("")).Status);
    }

    [Fact]
    public void Reads_the_pictures_with_who_made_them()
    {
        static string Picture(string more, string thumb = "https://api.openverse.org/v1/images/1/thumb/") =>
            $$"""{"foreign_landing_url":"https://www.flickr.com/1","thumbnail":"{{thumb}}",{{more}}}""";
        var found = WebSearch.ReadPictures(Pictures(string.Join(',',
            Picture("""  "title":"My car","creator":"Jane Doe","license":"by-sa","license_version":"2.0","mature":false  """),
            Picture("""  "title":null,"creator":null,"license":"cc0","license_version":"1.0"  """, "https://api.openverse.org/v1/images/2/thumb/"),
            Picture("""  "title":"Not for everybody","mature":true  """, "https://api.openverse.org/v1/images/3/thumb/"),
            Picture("""  "title":"Somewhere else"  """, "https://evil.test/track.png"))));
        Assert.Equal([("My car", "Jane Doe, CC BY-SA 2.0"), ("Untitled", "Maker unknown, CC0 1.0")], found.Data!.Select(c => (c.Title, c.Text)));
        Assert.Equal("https://api.openverse.org/v1/images/1/thumb/?full_size=true&compressed=true", WebSearch.Large(found.Data![0].Picture!).ToString());
    }

    [Fact]
    public void Too_many_searches_is_no_answer() => Each(
    [
        "", "[]", "{}", "<html>", """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"Error: Rate limited"}],"isError":true}}"""
    ], answer =>
    {
        Assert.Equal(FactStatus.CouldNotCheck, WebSearch.ReadPages(answer).Status);
        Assert.Equal(FactStatus.CouldNotCheck, WebSearch.ReadPictures(answer).Status);
    });

    [Fact]
    public void Only_the_words_go_out_and_not_too_many()
    {
        static string Words(string request) => JsonDocument.Parse(request).RootElement.GetProperty("params").GetProperty("arguments").GetProperty("query").GetString()!;
        Assert.Equal("fix a door", Words(WebSearch.PagesRequest(" fix a\n door ")));
        Assert.Equal(50, Words(WebSearch.PagesRequest(string.Join(' ', Enumerable.Range(1, 90)))).Split(' ').Length);
        Assert.Equal("https://api.openverse.org/v1/images/?page_size=6&q=red%20%26%20blue", WebSearch.Pictures("red & blue").AbsoluteUri);
        Assert.Contains("\"freshness\":\"week\"", WebSearch.PagesRequest("ferry news", news: true));
        Assert.DoesNotContain("freshness", WebSearch.PagesRequest("ferry news"));
    }

    [Fact]
    public void Says_how_old_it_is()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.FromHours(-5));
        string Ago(double minutes) => new WebCard("", new("https://a.test/"), "", now.AddMinutes(-minutes).ToUniversalTime()).Ago(now);
        Assert.Equal(["", "just now", "12 minutes ago", "1 hour ago", "3 hours ago", "Dec 29, 2026"], new double[] { -60, 1, 12, 61, 185, 1500 }.Select(Ago));
        Assert.Equal("", new WebCard("", new("https://a.test/"), "").Ago(now));
    }

    // ---------- what's said ----------

    private static readonly CommandParser Parser = new("Dwayne");

    private static VoiceCommand Search(string? words, string? what = null, string? browser = null, bool inBrowser = false) =>
        new(CommandKind.Search, words, what, browser, inBrowser ? "browser" : null);

    [Fact]
    public void What_to_search_for_and_where() => Each(
    [
        ("Dwayne, search for pictures of cars.", Search("cars", "pictures")), ("show me some pictures of a red fox", Search("red fox", "pictures")),
        ("find me car pictures", Search("car", "pictures")), ("photos of cats and dogs", Search("cats and dogs", "pictures")),
        ("search for sunset photos", Search("sunset", "pictures")), ("show me pictures of Mount Fuji in Chrome", Search("mount fuji", "pictures", "Chrome")),
        ("search google images for cars", Search("cars", "pictures", inBrowser: true)),
        ("search for pancake recipes", Search("pancake recipes")), ("look up the tallest building online", Search("the tallest building")), ("search this", Search(null)),
        ("google pancake recipes", Search("pancake recipes", inBrowser: true)),
        ("open a new tab and search for cats", Search("cats", inBrowser: true)), ("search for cats in Edge", Search("cats", browser: "Edge")),
    ], (said, meant) => Assert.Equal(meant, Assert.Single(Parser.ParseAll(said))));

    [Fact]
    public void The_owners_own_pictures_arent_on_the_web() => Each(
        ["open my pictures", "show me my photos", "show the pictures folder", "show me pictures of my kids"], said => Assert.NotEqual(CommandKind.Search, Parser.Parse(said).Kind));

    [Fact]
    public void What_is_said_about_the_cards() => Each(
    [
        ("show the second one", "open", "2"), ("Open number 3.", "open", "3"), ("the last picture", "open", "last"), ("open result two", "open", "2"),
        ("next picture", "next", null), ("show me the previous one", "previous", null), ("show all of them", "all", null), ("go back to the results", "all", null),
        ("close the pictures", "close", null), ("close this picture", "close one", null), ("open the first one in Chrome", "browser", "1"), ("open it in the browser", "browser", null),
    ], (said, what, which) => Assert.Equal(new VoiceCommand(CommandKind.Card, what, Detail: which), CardPhrases.Parse(said)));

    [Fact]
    public void And_what_isnt_about_them() => Each(
        ["two", "open Chrome", "next song", "next tab", "close this tab", "close it", "click the second link", "open the door", "show me pictures of cars", "search for cats in Chrome", "play the last video"],
        said => Assert.Null(CardPhrases.Parse(said)));
}
