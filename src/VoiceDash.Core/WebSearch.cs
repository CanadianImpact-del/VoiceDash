using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Something that was found on the web, for a card on the dashboard.</summary>
/// <param name="Address">The page it's on.</param>
/// <param name="Text">What the page says about itself. For a picture: who made it and under which licence, which has to be shown with it.</param>
/// <param name="Published">Null when that isn't known.</param>
/// <param name="Picture">Where a small copy of its picture is. Null when there's none.</param>
public sealed record WebCard(string Title, Uri Address, string Text, DateTimeOffset? Published = null, Uri? Picture = null)
{
    public string Site => PageRules.SiteName(Address);

    /// <summary>"12 minutes ago", "3 hours ago", "Dec 24, 2026". Empty when nobody knows.</summary>
    public string Ago(DateTimeOffset now) => Published is not { } then ? "" : (now - then) switch
    {
        { TotalMinutes: < -5 } => "", // a clock is wrong
        { TotalMinutes: < 1.5 } => "just now",
        { TotalMinutes: < 60 } age => $"{age.TotalMinutes:0} minutes ago",
        { TotalHours: < 1.5 } => "1 hour ago",
        { TotalHours: < 24 } age => $"{age.TotalHours:0} hours ago",
        _ => then.ToOffset(now.Offset).ToString("MMM d, yyyy", CultureInfo.InvariantCulture),
    };
}

public enum SearchKind { Pages, Pictures, News }

/// <summary>
/// Searches the web without a browser, a sign-in or a model: pages with You.com's free search, and pictures with Openverse, which has those whose makers
/// let others use them. What comes back was written by strangers, so it's only shown: nothing in it is an order, and no model gets to see it.
/// </summary>
public static class WebSearch
{
    /// <summary>As many as fit on the dashboard at once.</summary>
    public const int Most = 6;
    public const string PagesFrom = "You.com", PicturesFrom = "Openverse";

    private const int LongestTitle = 140, LongestText = 320;

    public static readonly Uri Pages = new("https://api.you.com/mcp/free");
    private static readonly Uri PicturesHome = new("https://api.openverse.org/");

    /// <summary>What You.com gets: the words, and nothing about who asks. It takes 50 words at most.</summary>
    /// <param name="news">Only what's new this week.</param>
    public static string PagesRequest(string words, bool news = false)
    {
        var wanted = new Dictionary<string, object> { ["query"] = Shorten(words, 50, 400), ["count"] = Most };
        if (news) wanted["freshness"] = "week";
        return JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "you-search", arguments = wanted } });
    }

    /// <summary>What Openverse gets: the same. It leaves out what isn't for everybody by itself.</summary>
    public static Uri Pictures(string words) => new(PicturesHome, $"v1/images/?page_size={Most}&q={Uri.EscapeDataString(Shorten(words, 30, 200))}");

    /// <summary>The same picture, as large as it is there.</summary>
    public static Uri Large(Uri picture) => picture.Host == PicturesHome.Host ? new(picture, "?full_size=true&compressed=true") : picture;

    private static string Shorten(string words, int most, int longest)
    {
        var all = string.Join(' ', words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(most));
        return all.Length > longest ? all[..longest] : all;
    }

    /// <summary>What You.com answered.</summary>
    public static Fact<IReadOnlyList<WebCard>> ReadPages(string answer) => Read(answer, PagesFrom, root =>
    {
        // It says so when too many people are searching at the moment.
        if (!root.TryGetProperty("result", out var result) || result.TryGetProperty("isError", out var failed) && failed.ValueKind == JsonValueKind.True) return null;
        return result.GetProperty("structuredContent").GetProperty("results").TryGetProperty("web", out var pages) ? [.. pages.EnumerateArray().Select(Page)] : [];
    });

    private static WebCard? Page(JsonElement page) =>
        Address(page, "url") is { } address && Words(page, "title", LongestTitle) is { Length: > 0 } title
            ? new(title, address, Words(page, "description", LongestText) is { Length: > 0 } text ? text : FirstSnippet(page), When(page, "page_age"))
            : null;

    private static string FirstSnippet(JsonElement page) =>
        page.TryGetProperty("snippets", out var snippets) && snippets.ValueKind == JsonValueKind.Array && snippets.EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.String } first
            ? Clean(first.GetString()!, LongestText) : "";

    /// <summary>What Openverse answered. Only pictures that it has a copy of itself: then nobody else gets to know who looks at them.</summary>
    public static Fact<IReadOnlyList<WebCard>> ReadPictures(string answer) => Read(answer, PicturesFrom, root => [.. root.GetProperty("results").EnumerateArray().Select(Picture)]);

    private static WebCard? Picture(JsonElement found) =>
        Address(found, "foreign_landing_url") is { } address && Address(found, "thumbnail") is { Scheme: "https" } picture && picture.Host == PicturesHome.Host
        && !(found.TryGetProperty("mature", out var mature) && mature.ValueKind == JsonValueKind.True)
            ? new(Words(found, "title", LongestTitle) is { Length: > 0 } title ? title : "Untitled", address, Credit(found), Picture: picture)
            : null;

    /// <summary>"Jane Doe, CC BY-SA 2.0".</summary>
    private static string Credit(JsonElement found)
    {
        var (maker, licence, version) = (Words(found, "creator", 60), Words(found, "license", 20), Words(found, "license_version", 10));
        var name = licence switch { "" => "licence unknown", "pdm" => "Public Domain Mark", "cc0" => "CC0", _ => "CC " + licence.ToUpperInvariant() };
        return $"{(maker.Length > 0 ? maker : "Maker unknown")}, {name} {version}".TrimEnd();
    }

    /// <param name="find">Null for what couldn't be read, which is left out. Null for all of it when the service says that it failed.</param>
    private static Fact<IReadOnlyList<WebCard>> Read(string answer, string from, Func<JsonElement, IReadOnlyList<WebCard?>?> find)
    {
        try
        {
            using var json = JsonDocument.Parse(WithoutStream(answer));
            if (find(json.RootElement) is { } found) return Fact.List<WebCard>([.. found.OfType<WebCard>().DistinctBy(c => c.Picture ?? c.Address).Take(Most)]);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return Fact<IReadOnlyList<WebCard>>.NotChecked($"{from} has no answer right now.");
    }

    /// <summary>The answer may come as one message of a stream.</summary>
    private static string WithoutStream(string answer) =>
        answer.TrimStart() is var text && (text.StartsWith("event:", StringComparison.Ordinal) || text.StartsWith("data:", StringComparison.Ordinal))
            ? text.Split('\n').FirstOrDefault(l => l.StartsWith("data:", StringComparison.Ordinal))?["data:".Length..] ?? "" : text;

    private static Uri? Address(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var address)
        && address is { Scheme: "https" or "http", UserInfo: "", Host.Length: > 0 } ? address : null;

    private static string Words(JsonElement from, string name, int longest) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? Clean(value.GetString()!, longest) : "";

    /// <summary>On one line, without what's only for a browser.</summary>
    internal static string Clean(string text, int longest) => GitSource.Line(WebUtility.HtmlDecode(Regex.Replace(text, "</?[A-Za-z][^<>]{0,200}>", " ")), longest);

    private static DateTimeOffset? When(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : null;
}
