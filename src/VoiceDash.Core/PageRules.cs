using System.Net;
using System.Net.Sockets;

namespace VoiceDash.Core;

/// <summary>Which addresses a page may be read from, and how much of its address goes to Claude.</summary>
public static class PageRules
{
    private static readonly IPNetwork[] NotPublic4 = new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24",
        "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
    }.Select(IPNetwork.Parse).ToArray();

    private static readonly IPNetwork Global6 = IPNetwork.Parse("2000::/3"), Translated = IPNetwork.Parse("64:ff9b::/96"), SixToFour = IPNetwork.Parse("2002::/16");
    private static readonly IPNetwork[] NotPublic6 = new[] { "2001::/23", "2001:db8::/32", "3fff::/20" }.Select(IPNetwork.Parse).ToArray();

    /// <summary>Is this an address on the public internet? Everything else is this PC, the home or office network, or reserved.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork) return !NotPublic4.Any(n => n.Contains(address));
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return false;
        // These carry an IPv4 address inside, which is where they lead.
        var bytes = address.GetAddressBytes();
        if (Translated.Contains(address)) return IsPublic(new IPAddress(bytes[12..16]));
        if (SixToFour.Contains(address)) return IsPublic(new IPAddress(bytes[2..6]));
        return Global6.Contains(address) && !NotPublic6.Any(n => n.Contains(address));
    }

    /// <summary>The address as Claude gets it: what comes after "?" and "#", and a user name or password, can identify or sign in the user.</summary>
    public static string ForModel(Uri address) =>
        address.GetComponents(UriComponents.Scheme | UriComponents.Host | UriComponents.Port | UriComponents.Path, UriFormat.UriEscaped);

    /// <summary>The site as shown to the user.</summary>
    public static string SiteName(Uri address) => address.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? address.IdnHost[4..] : address.IdnHost;

    /// <summary>Is the page on one of these sites, or a part of one ("mail.example.com" for "example.com")?</summary>
    public static bool IsBlocked(Uri address, IEnumerable<string> sites)
    {
        var host = address.IdnHost.TrimEnd('.');
        return sites.Select(CleanSite).OfType<string>().Any(s => host.Equals(s, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>"https://www.Example.com/login" as typed in Settings -> "example.com". Null when it isn't a site.</summary>
    public static string? CleanSite(string typed)
    {
        var s = typed.Trim().TrimStart('*', '.');
        if (s.Length == 0) return null;
        if (!s.Contains("://", StringComparison.Ordinal)) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return null;
        return SiteName(uri).TrimEnd('.').ToLowerInvariant();
    }
}

public static class Listening
{
    /// <summary>
    /// Should this audio be turned into words at all? With the wake word off, only when VoiceDash is expecting something:
    /// after the hotkey or the talk button, or while a question waits for its answer.
    /// </summary>
    public static bool ShouldTranscribe(bool noticeAccepted, bool muted, bool wakeWordOn, bool expecting) =>
        noticeAccepted && !muted && (wakeWordOn || expecting);
}
