using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>The readable text of a web page: no scripts, menus or footers, just what a person would read.</summary>
public static partial class PageText
{
    public const int MaxChars = 40_000;

    [GeneratedRegex(@"<(script|style|noscript|svg|template|iframe|nav|footer|header|aside|form|button|select)\b[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 3000)]
    private static partial Regex Junk();
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();
    [GeneratedRegex(@"<title\b[^>]*>(.*?)</title\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Title();
    [GeneratedRegex(@"<meta\b[^>]*(?:name|property)\s*=\s*[""'](?:description|og:description)[""'][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaDescription();
    [GeneratedRegex(@"content\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase)]
    private static partial Regex Content();
    [GeneratedRegex(@"<(main|article)\b[^>]*>(.*)</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 3000)]
    private static partial Regex MainPart();
    [GeneratedRegex(@"<\s*(?:br|/p|/div|/li|/h[1-6]|/tr|/section|/article|/blockquote|/pre|/dd|/dt)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();
    [GeneratedRegex(@"<\s*li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();
    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();
    [GeneratedRegex(@"[ \t\f\v\u00a0]+")]
    private static partial Regex Spaces();
    [GeneratedRegex(@"\n\s*\n+")]
    private static partial Regex BlankLines();

    public static (string Title, string Text) Extract(string html)
    {
        var title = Clean(Title().Match(html) is { Success: true } t ? t.Groups[1].Value : "");
        var description = "";
        if (MetaDescription().Match(html) is { Success: true } meta && Content().Match(meta.Value) is { Success: true } c)
            description = Clean(c.Groups[1].Success ? c.Groups[1].Value : c.Groups[2].Value);

        var body = Comment().Replace(html, " ");
        body = Junk().Replace(body, " ");
        // The article itself when the page marks it, unless that leaves hardly anything.
        if (MainPart().Match(body) is { Success: true } main && Tag().Replace(main.Groups[2].Value, "").Trim().Length > 200)
            body = main.Groups[2].Value;

        body = LineBreak().Replace(body, "\n");
        body = ListItem().Replace(body, "\n• ");
        body = Tag().Replace(body, " ");
        body = WebUtility.HtmlDecode(body);
        body = Spaces().Replace(body, " ");
        var lines = body.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != "•");
        body = BlankLines().Replace(string.Join("\n", lines), "\n").Trim();

        var text = new StringBuilder();
        if (description.Length > 0 && !body.Contains(description, StringComparison.Ordinal)) text.Append(description).Append('\n');
        text.Append(body);
        var result = text.ToString();
        if (result.Length > MaxChars) result = result[..MaxChars] + "\n[The page goes on; this is the first part.]";
        return (title, result);
    }

    private static string Clean(string s) => Spaces().Replace(WebUtility.HtmlDecode(Tag().Replace(s, " ")).Replace('\n', ' '), " ").Trim();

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
