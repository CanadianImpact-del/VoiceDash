namespace VoiceDash.Core;

/// <summary>Spoken browser names: "google chrome", "microsoft edge", "mozilla"...</summary>
public static class Browsers
{
    private static readonly (string Name, string[] Aliases)[] Known =
    [
        ("Chrome", ["chrome", "google chrome", "google"]),
        ("Edge", ["edge", "microsoft edge"]),
        ("Firefox", ["firefox", "mozilla firefox", "mozilla", "fire fox"]),
        ("Brave", ["brave", "brave browser"]),
        ("Opera", ["opera", "opera gx"]),
        ("Vivaldi", ["vivaldi"]),
    ];

    /// <summary>The browser's name ("Chrome"), or null when the words aren't a browser.</summary>
    public static string? Find(string? spoken)
    {
        if (spoken is null) return null;
        var s = TextNormalizer.Normalize(spoken);
        foreach (var prefix in new[] { "the ", "my " }) if (s.StartsWith(prefix, StringComparison.Ordinal)) s = s[prefix.Length..];
        foreach (var suffix in new[] { " browser", " web browser" }) if (s.EndsWith(suffix, StringComparison.Ordinal) && s.Length > suffix.Length) s = s[..^suffix.Length];
        foreach (var (name, aliases) in Known)
            if (aliases.Contains(s)) return name;
        return null;
    }

    /// <summary>Splits "google earth in chrome" into ("google earth", "Chrome"). No browser at the end: (text, null).</summary>
    public static (string Text, string? Browser) SplitTrailing(string text)
    {
        foreach (var joiner in new[] { " in ", " on ", " using ", " with " })
        {
            int i = text.LastIndexOf(joiner, StringComparison.Ordinal);
            if (i <= 0) continue;
            var browser = Find(text[(i + joiner.Length)..]);
            if (browser is not null) return (text[..i].Trim(), browser);
        }
        return (text, null);
    }
}
