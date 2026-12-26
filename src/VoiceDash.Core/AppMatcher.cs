namespace VoiceDash.Core;

public enum MatchStatus { Found, Ambiguous, NotFound }

public sealed record MatchResult(MatchStatus Status, AppEntry? App, IReadOnlyList<AppEntry> Candidates)
{
    public static MatchResult None { get; } = new(MatchStatus.NotFound, null, []);
}

/// <summary>Finds the app a user meant: exact name or alias first, then whole words, then small mishearings.</summary>
public sealed class AppMatcher
{
    private readonly IReadOnlyList<AppEntry> _apps;

    public AppMatcher(IEnumerable<AppEntry> apps)
    {
        ArgumentNullException.ThrowIfNull(apps);
        _apps = apps.ToList();
    }

    public MatchResult Match(string? spoken)
    {
        var key = TextNormalizer.Normalize(spoken);
        if (key.Length == 0 || _apps.Count == 0) return MatchResult.None;
        var compactKey = key.Replace(" ", string.Empty);

        // 1. Exact name or alias, ignoring spaces ("vs code" = "VSCode").
        var exact = _apps.Where(a => a.SpokenNames().Any(n => TextNormalizer.Compact(n) == compactKey)).ToList();
        if (exact.Count > 0) return Result(exact);

        // 2. Every spoken word appears as a whole word in a name ("chrome" -> "Google Chrome").
        var keyWords = key.Split(' ');
        var words = _apps.Where(a => a.SpokenNames().Any(n =>
        {
            var nameWords = TextNormalizer.Normalize(n).Split(' ');
            return keyWords.All(nameWords.Contains);
        })).ToList();
        if (words.Count > 0) return Result(words);

        // 3. Close spelling, for recognizer mistakes ("spotty fy" -> "Spotify").
        int allowed = compactKey.Length <= 3 ? 0 : compactKey.Length <= 6 ? 1 : 2;
        if (allowed == 0) return MatchResult.None;

        var scored = _apps
            .Select(a => (App: a, Distance: FuzzyForms(a).Select(f => Levenshtein(f, compactKey)).DefaultIfEmpty(int.MaxValue).Min()))
            .Where(x => x.Distance <= allowed)
            .ToList();
        if (scored.Count == 0) return MatchResult.None;

        int best = scored.Min(x => x.Distance);
        return Result(scored.Where(x => x.Distance == best).Select(x => x.App).ToList());
    }

    /// <summary>Each whole name squashed together, plus each word of it ("crome" vs "chrome" in "Google Chrome").</summary>
    private static IEnumerable<string> FuzzyForms(AppEntry app) => app.SpokenNames()
        .SelectMany(n => TextNormalizer.Normalize(n).Split(' ').Append(TextNormalizer.Compact(n)))
        .Where(f => f.Length > 3);

    private static MatchResult Result(List<AppEntry> hits) => hits.Count == 1
        ? new MatchResult(MatchStatus.Found, hits[0], hits)
        : new MatchResult(MatchStatus.Ambiguous, null, hits);

    internal static int Levenshtein(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[b.Length];
    }
}
