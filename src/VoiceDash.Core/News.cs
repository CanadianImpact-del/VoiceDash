using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace VoiceDash.Core;

/// <param name="Link">The article's page, or "" when the feed gives none that's CBC's own.</param>
/// <param name="Text">What it's about, in a sentence or two. Often there's none.</param>
/// <param name="Picture">Only from CBC's own server.</param>
public sealed record Headline(string Title, string Link, string Text = "", DateTimeOffset? Published = null, Uri? Picture = null);

/// <summary>CBC's top stories, from its public feed. The headlines are others' words: they're read out and shown, and no model gets them.</summary>
public static partial class NewsFeed
{
    [GeneratedRegex("<img [^<>]{0,200}?src=['\"]([^'\"<>]{1,600})['\"]", RegexOptions.CultureInvariant)] private static partial Regex Image();
    [GeneratedRegex("<[^<>]*>", RegexOptions.CultureInvariant)] private static partial Regex Tag();

    public const int Most = 10;
    public static readonly Uri Address = new("https://www.cbc.ca/webfeed/rss/rss-topstories");

    public static Fact<IReadOnlyList<Headline>> Read(string xml)
    {
        XDocument feed;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            feed = XDocument.Load(reader);
        }
        catch (XmlException) { feed = new XDocument(); }
        if (feed.Root?.Name.LocalName != "rss") return Fact<IReadOnlyList<Headline>>.NotChecked("What CBC gave isn't a list of headlines.");
        return Fact.List<Headline>([.. feed.Descendants("item")
            .Select(i => new Headline(GitSource.Line((string?)i.Element("title") ?? "", 200), Link((string?)i.Element("link")),
                WebSearch.Clean(Tag().Replace((string?)i.Element("description") ?? "", " "), 320), Time((string?)i.Element("pubDate")), Picture((string?)i.Element("description"))))
            .Where(h => h.Title.Length > 0).DistinctBy(h => h.Title).Take(Most)]);
    }

    /// <summary>A page of CBC's own, and encrypted.</summary>
    public static bool IsArticle(Uri uri) => uri is { Scheme: "https", UserInfo: "" } && (uri.Host == "cbc.ca" || uri.Host.EndsWith(".cbc.ca", StringComparison.Ordinal));

    /// <summary>"Fri, 01 Jan 2027 04:01:15 EST". .NET only knows GMT by its letters.</summary>
    private static DateTimeOffset? Time(string? written) =>
        DateTimeOffset.TryParse(written?.Replace("EST", "-05:00").Replace("EDT", "-04:00"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private static Uri? Picture(string? description) =>
        Uri.TryCreate(WebUtility.HtmlDecode(Image().Match(description ?? "").Groups[1].Value), UriKind.Absolute, out var uri) && IsArticle(uri) ? uri : null;

    // Without what follows the "?", which only counts clicks. Brackets would end the link in the saved brief.
    private static string Link(string? link) => Uri.TryCreate(link?.Trim(), UriKind.Absolute, out var uri) && IsArticle(uri)
        ? uri.GetLeftPart(UriPartial.Path).Replace("(", "%28").Replace(")", "%29") : "";
}
