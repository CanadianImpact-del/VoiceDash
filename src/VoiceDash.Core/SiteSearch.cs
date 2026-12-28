using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>
/// Using a website's own search box without clicking it: the search address for well-known sites, and for any
/// other page, the address its search form would go to when submitted.
/// </summary>
public static partial class SiteSearch
{
    // Host ending -> search address; {q} is the words, {host} the page's own host (keeps "fr.wikipedia.org", "amazon.ca").
    private static readonly (string Host, string Template)[] Templates =
    [
        ("wikipedia.org", "https://{host}/w/index.php?search={q}"),
        ("youtube.com", "https://www.youtube.com/results?search_query={q}"),
        ("reddit.com", "https://www.reddit.com/search/?q={q}"),
        ("github.com", "https://github.com/search?q={q}"),
        ("stackoverflow.com", "https://stackoverflow.com/search?q={q}"),
        ("google.com", "https://www.google.com/search?q={q}"),
        ("google.ca", "https://www.google.ca/search?q={q}"),
        ("bing.com", "https://www.bing.com/search?q={q}"),
        ("duckduckgo.com", "https://duckduckgo.com/?q={q}"),
        ("x.com", "https://x.com/search?q={q}"),
        ("twitter.com", "https://x.com/search?q={q}"),
        ("imdb.com", "https://www.imdb.com/find/?q={q}"),
        ("twitch.tv", "https://www.twitch.tv/search?term={q}"),
        ("netflix.com", "https://www.netflix.com/search?q={q}"),
        ("pinterest.com", "https://www.pinterest.com/search/pins/?q={q}"),
        ("tiktok.com", "https://www.tiktok.com/search?q={q}"),
        ("linkedin.com", "https://www.linkedin.com/search/results/all/?keywords={q}"),
        ("cbc.ca", "https://www.cbc.ca/search?q={q}"),
        ("espn.com", "https://www.espn.com/search/_/q/{q}"),
    ];

    // Amazon and eBay have a site per country; the search path is the same on each.
    private static readonly (string Name, string Template)[] PerCountry =
    [
        ("amazon.", "https://{host}/s?k={q}"),
        ("ebay.", "https://{host}/sch/i.html?_nkw={q}"),
    ];

    /// <summary>The search address for a well-known site, or null.</summary>
    public static Uri? ForKnownSite(Uri site, string words)
    {
        var host = site.Host.ToLowerInvariant();
        foreach (var (ending, template) in Templates)
            if (host == ending || host.EndsWith("." + ending, StringComparison.Ordinal)) return Fill(template, host, words);
        foreach (var (name, template) in PerCountry)
            if (host.StartsWith(name, StringComparison.Ordinal) || host.Contains("." + name, StringComparison.Ordinal)) return Fill(template, host, words);
        return null;
    }

    private static Uri Fill(string template, string host, string words) =>
        new(template.Replace("{host}", host).Replace("{q}", Uri.EscapeDataString(words)));

    [GeneratedRegex(@"<form\b(?<attrs>[^>]*)>(?<body>.*?)</form\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, 3000)]
    private static partial Regex Form();
    [GeneratedRegex(@"<input\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InputTag();
    [GeneratedRegex(@"\b(?<name>[a-z-]+)\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();

    private static readonly HashSet<string> SearchNames =
        new(StringComparer.OrdinalIgnoreCase) { "q", "query", "search", "search_query", "s", "k", "keyword", "keywords", "term", "searchterm", "text", "p", "wd", "_nkw" };

    /// <summary>
    /// The address the page's search box would go to with these words, read from its HTML form. Null when the page
    /// has no plain search form (some sites build theirs with scripts only).
    /// </summary>
    public static Uri? FromPageForm(string html, Uri page, string words)
    {
        (int Score, Uri Url)? best = null;
        foreach (Match form in Form().Matches(html))
        {
            var formAttrs = Attributes(form.Groups["attrs"].Value);
            var method = formAttrs.GetValueOrDefault("method", "get");
            if (!method.Equals("get", StringComparison.OrdinalIgnoreCase)) continue; // a POST form could change something

            string? field = null;
            int score = 0;
            var hidden = new List<(string, string)>();
            foreach (Match input in InputTag().Matches(form.Groups["body"].Value))
            {
                var a = Attributes(input.Value);
                var type = a.GetValueOrDefault("type", "text").ToLowerInvariant();
                if (!a.TryGetValue("name", out var name) || name.Length == 0) continue;
                if (type == "hidden") { hidden.Add((name, a.GetValueOrDefault("value", ""))); continue; }
                if (type is not ("search" or "text") || field is not null) continue;

                int s = type == "search" ? 3 : 0;
                if (SearchNames.Contains(name)) s += 2;
                if (a.GetValueOrDefault("placeholder", "").Contains("search", StringComparison.OrdinalIgnoreCase)
                    || a.GetValueOrDefault("aria-label", "").Contains("search", StringComparison.OrdinalIgnoreCase)) s += 2;
                if (s == 0) continue;
                field = name;
                score = s;
            }
            if (field is null) continue;
            if (formAttrs.GetValueOrDefault("role", "") == "search" || formAttrs.GetValueOrDefault("id", "").Contains("search", StringComparison.OrdinalIgnoreCase)
                || formAttrs.GetValueOrDefault("class", "").Contains("search", StringComparison.OrdinalIgnoreCase)) score += 2;

            var action = WebUtility.HtmlDecode(formAttrs.GetValueOrDefault("action", ""));
            if (!Uri.TryCreate(page, action, out var target) || target.Scheme is not ("http" or "https")) continue;
            var query = new StringBuilder();
            foreach (var (name, value) in hidden.Append((field, words)))
            {
                if (query.Length > 0) query.Append('&');
                query.Append(Uri.EscapeDataString(WebUtility.HtmlDecode(name))).Append('=').Append(Uri.EscapeDataString(WebUtility.HtmlDecode(value)));
            }
            var url = new UriBuilder(target) { Query = query.ToString(), Fragment = "" }.Uri;
            if (best is null || score > best.Value.Score) best = (score, url);
        }
        return best?.Url;
    }

    private static Dictionary<string, string> Attributes(string tag)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Attribute().Matches(tag)) result.TryAdd(m.Groups["name"].Value, m.Groups["v"].Value);
        return result;
    }

    /// <summary>Is the spoken name a site VoiceDash can search ("youtube", "wikipedia", "amazon")?</summary>
    public static bool IsSearchable(string spokenSite) =>
        WebSites.Resolve(spokenSite) is { } uri && ForKnownSite(uri, "x") is not null;
}
