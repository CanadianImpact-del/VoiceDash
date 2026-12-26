using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>
/// Picks a playlist from the names of the rows in Spotify's "Your Library", which look like
/// "Discover Weekly Playlist • Made for sam" or "Liked Songs Pinned Playlist • sam". Spotify lists the most
/// recently played first, with pinned ones on top.
/// </summary>
public static class SpotifyLibrary
{
    public sealed record Playlist(string Title, bool Pinned, int Row);

    // Greedy, so a playlist called "My Playlist" keeps its whole name.
    private static readonly Regex PlaylistRow = new(@"^(?<title>.+)\s+Playlist\s+•", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>The playlists among the rows; singles, albums, artists, podcasts and folders are left out.</summary>
    public static IReadOnlyList<Playlist> Playlists(IReadOnlyList<string> rows)
    {
        const string pin = " Pinned";
        var list = new List<Playlist>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (PlaylistRow.Match(rows[i]) is not { Success: true } m) continue;
            var title = m.Groups["title"].Value.Trim();
            bool pinned = title.EndsWith(pin, StringComparison.Ordinal);
            list.Add(new Playlist(pinned ? title[..^pin.Length].Trim() : title, pinned, i));
        }
        return list;
    }

    /// <summary>The playlist with that name, or for null the last one played. Null when there's none.</summary>
    public static Playlist? Pick(IReadOnlyList<string> rows, string? name)
    {
        var playlists = Playlists(rows);
        // Pinned ones stay on top however long ago they were played.
        if (name is null) return playlists.FirstOrDefault(p => !p.Pinned);
        var said = TextNormalizer.Compact(name);
        if (said.Length == 0) return null;
        if (playlists.FirstOrDefault(p => TextNormalizer.Compact(p.Title) == said) is { } exact) return exact;
        int best = PageText.BestTab(playlists.Select(p => p.Title).ToList(), name);
        return best < 0 ? null : playlists[best];
    }

    /// <summary>What a [[spotify: ...]] tag from Claude asks for: the action, and the playlist name (null for the latest).</summary>
    public static (string Action, string? Name) FromTag(string target)
    {
        var t = TextNormalizer.Normalize(target);
        return t switch
        {
            "play" or "resume" => ("play", null),
            "pause" or "stop" => ("pause", null),
            "next" or "skip" => ("next", null),
            "previous" or "back" => ("previous", null),
            "latest" or "latest playlist" or "last playlist" or "playlist" => ("playlist", null),
            _ => ("playlist", t.EndsWith(" playlist", StringComparison.Ordinal) ? t[..^" playlist".Length] : t),
        };
    }
}
