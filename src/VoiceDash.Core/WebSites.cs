using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Turns a spoken website ("reddit dot com", "YouTube", "bbc.co.uk") into an address.</summary>
public static partial class WebSites
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "https://www.youtube.com",
        ["google"] = "https://www.google.com",
        ["gmail"] = "https://mail.google.com",
        ["google drive"] = "https://drive.google.com",
        ["google maps"] = "https://maps.google.com",
        ["maps"] = "https://maps.google.com",
        ["google docs"] = "https://docs.google.com",
        ["reddit"] = "https://www.reddit.com",
        ["netflix"] = "https://www.netflix.com",
        ["amazon"] = "https://www.amazon.ca",
        ["facebook"] = "https://www.facebook.com",
        ["instagram"] = "https://www.instagram.com",
        ["twitter"] = "https://x.com",
        ["wikipedia"] = "https://en.wikipedia.org",
        ["github"] = "https://github.com",
        ["outlook"] = "https://outlook.live.com",
        ["hotmail"] = "https://outlook.live.com",
        ["linkedin"] = "https://www.linkedin.com",
        ["twitch"] = "https://www.twitch.tv",
        ["claude"] = "https://claude.ai",
        ["duckduckgo"] = "https://duckduckgo.com",
        ["tiktok"] = "https://www.tiktok.com",
        ["pinterest"] = "https://www.pinterest.com",
        ["ebay"] = "https://www.ebay.ca",
        ["espn"] = "https://www.espn.com",
        ["cbc"] = "https://www.cbc.ca",
        ["weather network"] = "https://www.theweathernetwork.com",
    };

    private static readonly HashSet<string> Tlds =
        ["com", "org", "net", "ca", "io", "tv", "gov", "edu", "ai", "app", "dev", "uk", "co", "me", "info", "us", "gg"];

    [GeneratedRegex(@"^(?:the\s+)?(.+?)(?:\s+(?:website|site|web\s*site|page|home\s*page))?$")]
    private static partial Regex Wrapper();

    /// <summary>True for a name of a well-known site ("youtube"), so "open youtube" can fall back to it.</summary>
    public static bool IsKnown(string spoken) => Known.ContainsKey(Clean(spoken));

    /// <summary>The address, or null when it's neither a known site nor something like "name.com".</summary>
    public static Uri? Resolve(string spoken)
    {
        var name = Clean(spoken);
        if (name.Length == 0) return null;
        if (Known.TryGetValue(name, out var known)) return new Uri(known);

        // "reddit com", "reddit dot com", "bbc co uk": the trailing words are the domain ending.
        var words = name.Replace(" dot ", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int tail = words.Count;
        while (tail > 1 && Tlds.Contains(words[tail - 1])) tail--;
        if (tail == words.Count || tail == 0) return null;
        var host = string.Concat(words.Take(tail)) + "." + string.Join('.', words.Skip(tail));
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        return Uri.TryCreate("https://" + host, UriKind.Absolute, out var uri) && uri.Host.Contains('.') ? uri : null;
    }

    private static string Clean(string spoken)
    {
        // Keep dots: "reddit.com" becomes "reddit com" for the matching below.
        var text = TextNormalizer.Normalize(spoken.Replace('.', ' ').Replace('/', ' '));
        if (text.StartsWith("www ", StringComparison.Ordinal)) text = text[4..];
        if (text.StartsWith("https ", StringComparison.Ordinal) || text.StartsWith("http ", StringComparison.Ordinal))
            text = text[(text.IndexOf(' ') + 1)..];
        var m = Wrapper().Match(text);
        return (m.Success ? m.Groups[1].Value : text).Trim();
    }
}
