namespace VoiceDash.App;

/// <summary>Small changes to words that are shown or said.</summary>
internal static class Wording
{
    /// <summary>"a, b or c".</summary>
    public static string JoinOr(IEnumerable<string> names) => Join(names, " or ");

    /// <summary>"a, b and c".</summary>
    public static string JoinAnd(IEnumerable<string> names) => Join(names, " and ");

    private static string Join(IEnumerable<string> names, string last)
    {
        var list = names.ToList();
        return list.Count <= 1 ? string.Concat(list) : string.Join(", ", list.Take(list.Count - 1)) + last + list[^1];
    }

    public static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
