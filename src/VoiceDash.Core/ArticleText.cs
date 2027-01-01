using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

public enum ArticlePartKind { Text, Heading, Item }

/// <summary>A paragraph, a heading, or one line of a list.</summary>
/// <param name="Marker">What's in front of a line of a list: "•", or its number.</param>
public sealed record ArticlePart(ArticlePartKind Kind, string Text, string Marker = "");

/// <summary>
/// What a person wants to read of a page: its paragraphs, headings and lists, without the menus and everything else around them. That's for the dashboard.
/// What a model gets comes from <see cref="PageText"/>, which leaves less out.
/// </summary>
public static partial class ArticleText
{
    private const int MostParts = 3000, MostCharacters = 30_000;
    // Characters: less is no article, and this much is one in any case.
    private const int Least = 500, Enough = 1500;

    // Tables and captions can't be read without their lines and pictures.
    private static readonly string[] Junk =
        ["noscript", "svg", "template", "iframe", "nav", "footer", "header", "aside", "form", "button", "select", "figure", "table", "dialog", "video", "audio"];
    private static readonly HashSet<string> Blocks =
        ["p", "div", "section", "article", "main", "ul", "ol", "li", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "dl", "dt", "dd", "br", "hr", "center", "details", "summary"];

    // "[12]" and "[edit]" are for clicking on.
    [GeneratedRegex(@"\[(?:\d{1,3}|[a-z]|edit|citation needed)\]", RegexOptions.CultureInvariant)] private static partial Regex Notes();
    // What comes under these is about something else.
    [GeneratedRegex(@"^(?:about (?:the|our) authors?|related(?: (?:articles?|stories|posts?|content|topics|links|news|reading|pages|videos))?|(?:more|most|popular|latest) (?:from|stories|articles|posts|news|read|popular)\b.*" +
        @"|recommended\b.*|you (?:may|might)\b.*|(?:leave a )?(?:comments?|reply)|see also|references|footnotes|sources|external links|further reading|trending\b.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SomethingElse();
    // A link to another page, in between.
    [GeneratedRegex(@"^read (?:more|next|also)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex ReadMore();

    private readonly record struct Piece(ArticlePart Part, int Level)
    {
        public bool IsHeading => Level > 0;
        public bool IsItem => Part.Kind == ArticlePartKind.Item;
        public int Words { get; } = Part.Text.Count(c => c == ' ') + 1;
        /// <summary>It's a sentence or more, unlike what's in a menu.</summary>
        public bool Says => !IsHeading && Words >= 12 && Part.Text.AsSpan().IndexOfAny(".,:!?…") >= 0;
        /// <summary>"Share", "Hide images".</summary>
        public bool IsButton => Part.Kind == ArticlePartKind.Text && (Words < 4 && !Part.Text.Any(c => char.IsDigit(c) || c is '.' or ':' or '!' or '?') || Words <= 20 && ReadMore().IsMatch(Part.Text));
        public bool IsAboutOthers => !IsItem && Words <= 8 && SomethingElse().IsMatch(Part.Text);
    }

    /// <returns>Empty when there's nothing that looks like an article: a list of links, a shop, or a page that only a browser can put together.</returns>
    public static IReadOnlyList<ArticlePart> Read(string html)
    {
        if (Recipe(html) is { } recipe) return recipe;
        var (all, article, main) = Pieces(html);
        // The article itself when the page marks it, unless most of the text is somewhere else.
        var found = new[] { article, main, 0..all.Count }.Select(r => Trim(all[r])).Select(parts => (Parts: parts, Length: parts.Sum(p => p.Text.Length))).ToList();
        var best = found.First(f => f.Length >= Enough || f.Length * 5 >= found.Max(o => o.Length) * 2);
        return best.Length >= Least ? best.Parts : [];
    }

    private static (List<Piece> All, Range Article, Range Main) Pieces(string html)
    {
        var all = new List<Piece>();
        var words = new StringBuilder();
        var lists = new Stack<int>(); // for each that's open: the number of its last line, or -1 when they have none
        var marked = new Dictionary<string, (int From, int To)>(); // the first <main> and <article>, each up to where the last one ends
        int level = 0;
        string? marker = null;
        bool begun = false; // there's a word in it already
        (bool AtStart, int To) bold = default;

        void EndOfPiece()
        {
            if (Notes().Replace(HtmlReader.Words(words.ToString()), "") is { Length: > 0 } text)
            {
                // All of it in bold letters is a heading too.
                int heads = level > 0 ? level : marker is null && bold.AtStart && words.Length <= 120 && string.IsNullOrWhiteSpace(words.ToString(bold.To, words.Length - bold.To)) ? 7 : 0;
                all.Add(new(heads > 0 ? new(ArticlePartKind.Heading, text) : marker is null ? new(ArticlePartKind.Text, text) : new(ArticlePartKind.Item, text, marker), heads));
                if (marker is not null) marker = ""; // the same line goes on
            }
            words.Clear();
            (bold, begun) = (default, false);
        }

        for (var page = new HtmlReader(html, Junk); all.Count < MostParts && page.Next();)
        {
            words.Append(page.Text);
            begun |= !page.Text.IsWhiteSpace();
            var (name, closes) = page.Tag.StartsWith('/') ? (page.Tag[1..], true) : (page.Tag, false);
            if (name is "b" or "strong")
            {
                if (closes) bold.To = words.Length;
                else if (!begun) bold.AtStart = true;
            }
            if (name.Length > 0 && !Blocks.Contains(name)) continue;
            EndOfPiece();
            if (name is ['h', >= '1' and <= '6']) level = closes ? 0 : name[1] - '0';
            else if (name is "ul" or "ol")
            {
                marker = null;
                if (!closes) lists.Push(name == "ol" ? 0 : -1); else lists.TryPop(out _);
            }
            else if (name == "li")
            {
                marker = closes ? null : "•";
                if (!closes && lists.TryPop(out var last)) { lists.Push(last < 0 ? last : last + 1); if (last >= 0) marker = $"{last + 1}."; }
            }
            else if (name is "main" or "article")
            {
                if (!closes) marked.TryAdd(name, (all.Count, 0));
                else if (marked.TryGetValue(name, out var part)) marked[name] = part with { To = all.Count };
            }
        }
        Range Marked(string name) => marked.GetValueOrDefault(name) is var (from, to) && to > from ? from..to : 0..0;
        return (all, Marked("article"), Marked("main"));
    }

    /// <summary>From the first paragraph to the last. What's before and after that are menus, buttons and other pages.</summary>
    private static List<ArticlePart> Trim(List<Piece> all)
    {
        // A lone sentence above a menu, such as a note about cookies, isn't where it begins.
        int First(int after) => Enumerable.Range(after, all.Count - after).FirstOrDefault(i => all[i].Says && all.Skip(i + 1).Take(15).Any(p => p.Says), -1);
        int Length(int first, int end) => all[first..end].Where(p => p.Says).Sum(p => p.Part.Text.Length);

        // The page's own title is above it. What's above that is about other pages, unless it's a lot.
        int title = Math.Max(0, all.FindLastIndex(p => p.Level == 1));
        int from = First(Length(0, title) * 5 < Length(title, all.Count) ? title : 0);
        for (int i = from; from >= 0 && i < all.Count; i++)
        {
            if (!all[i].IsAboutOthers) continue;
            var (before, after) = (Length(from, i), Length(i, all.Count));
            if (before >= Least || before >= after) all = all[..i]; // that was all of it
            else if (before * 5 < after && First(i) is > 0 and var next) from = i = next; // other pages are above it too
        }
        if (from < 0) return [];
        int to = all.FindLastIndex(p => p.Says);
        if (from > 0 && all[from - 1].Level > 1) from--;
        while (to + 1 < all.Count && all[to + 1].IsItem) to++;

        var parts = new List<ArticlePart>();
        var seen = new HashSet<string>();
        int length = 0;
        for (int i = from; i <= to && length < MostCharacters; i++)
        {
            var (part, level) = all[i];
            if (level > 0 && (i == to || all[i + 1].IsHeading && all[i + 1].Level <= level)) continue; // there's nothing under it
            if (all[i].IsButton || part.Text.Length > 30 && !seen.Add(part.Text)) continue;
            parts.Add(part);
            length += part.Text.Length;
        }
        return parts;
    }

    // ---------- recipes ----------

    /// <summary>Pages with recipes have them written out for search engines too, in a form without everything else.</summary>
    private static List<ArticlePart>? Recipe(string html)
    {
        for (int at = 0, tries = 0; tries < 10 && (at = html.IndexOf("application/ld+json", at, StringComparison.OrdinalIgnoreCase)) >= 0; tries++)
        {
            int from = html.IndexOf('>', at) + 1, to = from > 0 ? html.IndexOf("</script", from, StringComparison.OrdinalIgnoreCase) : -1;
            if (to < 0) return null;
            at = to;
            try
            {
                using var json = JsonDocument.Parse(html.AsMemory(from, to - from));
                if (FindRecipe(json.RootElement) is not { } recipe) continue;
                var (needed, steps) = (Lines(recipe, "recipeIngredient"), Lines(recipe, "recipeInstructions"));
                if (needed.Count == 0 || steps.Count == 0) continue;
                return
                [
                    .. Lines(recipe, "description").Take(1).Select(t => new ArticlePart(ArticlePartKind.Text, t)),
                    new(ArticlePartKind.Heading, Lines(recipe, "recipeYield").MaxBy(y => y.Length) is { } makes ? $"Ingredients ({makes})" : "Ingredients"),
                    .. needed.Select(t => new ArticlePart(ArticlePartKind.Item, t, "•")),
                    new(ArticlePartKind.Heading, "Steps"),
                    .. steps.Select((t, i) => new ArticlePart(ArticlePartKind.Item, t, $"{i + 1}.")),
                ];
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { } // the page itself may still be readable
        }
        return null;
    }

    private static JsonElement? FindRecipe(JsonElement within) => within.ValueKind switch
    {
        JsonValueKind.Array => within.EnumerateArray().Select(FindRecipe).FirstOrDefault(r => r is not null),
        JsonValueKind.Object when within.TryGetProperty("recipeIngredient", out _) => within,
        JsonValueKind.Object when within.TryGetProperty("@graph", out var all) => FindRecipe(all),
        _ => null,
    };

    private static List<string> Lines(JsonElement recipe, string name) => recipe.TryGetProperty(name, out var value) ? [.. Lines(value).Take(100)] : [];

    /// <summary>Steps are written as one text, a list of texts, or a list of steps, in sections or not.</summary>
    private static IEnumerable<string> Lines(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Split('\n').Select(l => WebSearch.Clean(l, 1500)).Where(l => l.Length > 0),
        JsonValueKind.Number => [value.ToString()],
        JsonValueKind.Array => value.EnumerateArray().SelectMany(Lines),
        JsonValueKind.Object when value.TryGetProperty("itemListElement", out var steps) => Lines(steps),
        JsonValueKind.Object when value.TryGetProperty("text", out var text) => Lines(text),
        _ => [],
    };
}
