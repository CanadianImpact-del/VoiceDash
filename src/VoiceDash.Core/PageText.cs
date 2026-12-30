using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>The readable text of a web page: no scripts, menus or footers, just what a person would read.</summary>
public static partial class PageText
{
    public const int MaxChars = 40_000;

    private const int MaxTitle = 1000; // also of the description

    private static readonly string[] Junk = ["noscript", "svg", "template", "iframe", "nav", "footer", "header", "aside", "form", "button", "select"];
    private static readonly HashSet<string> LineEnds =
        ["br", "/p", "/div", "/li", "/h1", "/h2", "/h3", "/h4", "/h5", "/h6", "/tr", "/section", "/article", "/blockquote", "/pre", "/dd", "/dt"];

    [GeneratedRegex(@"[ \t\f\v\u00a0]+")]
    private static partial Regex Spaces();

    public static (string Title, string Text) Extract(string html)
    {
        string title = "", description = "";
        var written = new StringBuilder();
        var main = new Dictionary<string, (int From, int To)>(); // the first <main> and <article>, each up to where the last one ends
        for (var page = new HtmlReader(html, Junk); page.Next();)
        {
            if (page.Tag == "/title" && title.Length == 0) title = HtmlReader.Words(Short(page.Text));
            else written.Append(page.Text);

            if (page.Tag == "meta" && description.Length == 0)
            {
                var meta = page.Attributes();
                if (new[] { "name", "property" }.Any(a => meta.GetValueOrDefault(a, "").ToLowerInvariant() is "description" or "og:description"))
                    description = HtmlReader.Words(Short(meta.GetValueOrDefault("content", "")));
            }
            else if (page.Tag is "main" or "article") main.TryAdd("/" + page.Tag, (written.Length, 0));
            else if (main.TryGetValue(page.Tag, out var part)) main[page.Tag] = part with { To = written.Length };

            written.Append(LineEnds.Contains(page.Tag) ? "\n" : page.Tag == "li" ? "\n• " : " ");
        }

        var all = written.ToString();
        // The article itself when the page marks it, unless that leaves hardly anything.
        var text = main.Values.Where(p => p.To > 0).OrderBy(p => p.From).Select(p => Lines(all[p.From..p.To])).FirstOrDefault(t => t.Length > 200) ?? Lines(all);
        if (description.Length > 0 && !text.Contains(description, StringComparison.Ordinal)) text = $"{description}\n{text}";
        return (title, text.Length > MaxChars ? text[..MaxChars] + "\n[The page goes on; this is the first part.]" : text);
    }

    private static string Short(ReadOnlySpan<char> text) => text[..Math.Min(text.Length, MaxTitle)].ToString();

    /// <summary>The lines with something in them, up to the longest text that's used.</summary>
    private static string Lines(string written)
    {
        var text = new StringBuilder();
        var decoded = WebUtility.HtmlDecode(written);
        foreach (var range in decoded.AsSpan().Split('\n'))
        {
            var line = Spaces().Replace(decoded[range], " ").Trim();
            if (line.Length > 0 && line != "•") text.Append(text.Length > 0 ? "\n" : "").Append(line);
            if (text.Length > MaxChars) break;
        }
        return text.ToString();
    }

    // Only Edge puts the profile name in the title ("- Personal - Microsoft Edge").
    [GeneratedRegex(@"^(.*?)(?: and \d+ more pages?)?(?: - [^-]{1,40} - Microsoft\W*Edge| - Microsoft\W*Edge| - Google Chrome| - Mozilla Firefox| - Brave| - Opera| - Vivaldi)$")]
    private static partial Regex BrowserWindowTitle();

    /// <summary>The page's title from a browser window's title ("Inbox and 3 more pages - Personal - Microsoft Edge" -> "Inbox").</summary>
    public static string PageTitle(string windowTitle) =>
        BrowserWindowTitle().Match(windowTitle) is { Success: true } m ? m.Groups[1].Value.Trim() : windowTitle.Trim();

    /// <summary>A browser's tab name without the extras it adds ("YouTube - Memory usage - 312 MB" -> "YouTube").</summary>
    public static string TabTitle(string name)
    {
        foreach (var marker in new[] { " - Memory usage", " - High memory usage", " - Audio playing", " - Pinned", " - Loading" })
        {
            int i = name.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i > 0) name = name[..i];
        }
        return name.Trim();
    }

    /// <summary>
    /// The tab whose title best matches the spoken words, or -1. Every spoken word (ignoring small ones) must
    /// appear in the title, so "youtube" finds "Cat videos - YouTube" but "news" doesn't pick a random tab.
    /// </summary>
    public static int BestTab(IReadOnlyList<string> titles, string spoken)
    {
        var words = TextNormalizer.Normalize(spoken).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("the" or "a" or "my" or "tab" or "page" or "one")).ToArray();
        if (words.Length == 0) return -1;
        var compactSpoken = string.Concat(words);
        int best = -1, bestScore = 0;
        for (int i = 0; i < titles.Count; i++)
        {
            var title = TextNormalizer.Normalize(titles[i]);
            var compactTitle = title.Replace(" ", "");
            int score = words.All(w => title.Contains(w, StringComparison.Ordinal)) ? 2 : compactTitle.Contains(compactSpoken) ? 1 : 0;
            if (score > bestScore) { best = i; bestScore = score; }
        }
        return best;
    }
}
