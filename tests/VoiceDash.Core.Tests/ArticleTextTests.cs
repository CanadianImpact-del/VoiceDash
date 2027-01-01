namespace VoiceDash.Core.Tests;

public class ArticleTextTests
{
    private static string Sentence(string about) => $"This is a whole sentence about {about}, and it says enough to be a part of the article itself.";
    private static ArticlePart Words(string text) => new(ArticlePartKind.Text, text);
    private static ArticlePart Heading(string text) => new(ArticlePartKind.Heading, text);
    private static ArticlePart Item(string marker, string text) => new(ArticlePartKind.Item, text, marker);

    private static readonly string Rest = string.Concat(Enumerable.Range(1, 5).Select(i => $"<p>{Sentence($"door number {i}")}</p>"));
    private static IEnumerable<ArticlePart> RestOfIt => Enumerable.Range(1, 5).Select(i => Words(Sentence($"door number {i}")));

    [Fact]
    public void An_article_without_what_is_around_it()
    {
        var page = $"""
            <html><head><title>Doors</title></head><body><header><p>{Sentence("the header")}</p></header><nav><ul><li>Home<li>News</ul></nav>
            <main><h2>Popular</h2><p>{Sentence("other pages, above the title")}</p><h1>How doors work</h1><p>By Jane</p><button>Share</button>
            <p>{Sentence("doors<sup>[1]</sup> &amp; <a href='/x'>hinges</a>")}</p><script>var a = "<p>no</p>";</script><figure><img src=a.jpg><figcaption>A door</figcaption></figure>
            <p><b>What you need</b></p><ul><li>Oil<li><p>A cloth</p></ul><p>Share</p><p>Read more: Why windows stick</p>
            <h2>Steps</h2><ol><li>Take out the pin.<ul><li>Gently.</ul><li>Oil it.</ol><h2>Nothing is under this</h2><h2>In the end</h2>{Rest}<p>{Sentence("door number 1")}</p>
            <h2>Related stories</h2><p>{Sentence("another page")}</p></main><footer><p>{Sentence("the footer")}</p></footer></body></html>
            """;
        Assert.Equal([Words(Sentence("doors & hinges")), Heading("What you need"), Item("•", "Oil"), Item("•", "A cloth"),
            Heading("Steps"), Item("1.", "Take out the pin."), Item("•", "Gently."), Item("2.", "Oil it."), Heading("In the end"), .. RestOfIt], ArticleText.Read(page));
        // A page whose <article> is only about who wrote it.
        Assert.Equal(RestOfIt, ArticleText.Read($"<main><div>{Rest}</div><article><p>{Sentence("Jane")}</p><p>{Sentence("Joe")}</p></article></main>").Take(5));
    }

    [Fact]
    public void A_recipe_as_the_page_writes_it_for_search_engines()
    {
        static string Page(string json) => $"<script type='application/ld+json'>{json}</script><main>{Rest}</main>";
        const string recipe = """
            {"@graph":[{"@type":"WebPage"},{"@type":["Recipe"],"description":"Thin &amp; <b>crisp</b>.","recipeYield":["4","4 pancakes"],"recipeIngredient":["100 g flour"," 2 eggs "],
            "recipeInstructions":[{"@type":"HowToSection","itemListElement":[{"@type":"HowToStep","text":"Mix it."}]},{"@type":"HowToStep","text":"Fry it."}]}]}
            """;
        Assert.Equal([Words("Thin & crisp ."), Heading("Ingredients (4 pancakes)"), Item("•", "100 g flour"), Item("•", "2 eggs"), Heading("Steps"), Item("1.", "Mix it."), Item("2.", "Fry it.")],
            ArticleText.Read(Page(recipe)));
        foreach (var odd in new[] { "{", "[]", """{"recipeIngredient":[]}""", """{"recipeIngredient":["\ud800"],"recipeInstructions":"x"}""" }) Assert.Equal(RestOfIt, ArticleText.Read(Page(odd)));
    }

    [Fact]
    public void Pages_without_an_article() => Each(
    [
        "", "Hello", $"<p>{Sentence("too little")}</p><p>{Sentence("to read")}</p>", "<div id=root></div><script>start()</script>",
        string.Concat(Enumerable.Range(1, 200).Select(i => $"<li><a href=/{i}>A thing to buy, number {i}</a></li>")),
    ], page => Assert.Empty(ArticleText.Read(page)));
}
