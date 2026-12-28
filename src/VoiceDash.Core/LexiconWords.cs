namespace VoiceDash.Core;

/// <summary>
/// The words a voice with a word list knows. A word that isn't in the list would be left out without a sound, so it's put
/// together from parts that are: "voicedash" as "voice dash". For names it's a guess; the user's own list in Settings comes first.
/// </summary>
public sealed class LexiconWords
{
    private readonly HashSet<string> _words;
    private const int Longest = 24;

    public LexiconWords(IEnumerable<string> words) => _words = new(words, StringComparer.OrdinalIgnoreCase);

    /// <param name="files">Lines of a word followed by how it sounds.</param>
    public static LexiconWords Load(IEnumerable<string> files) =>
        new(files.SelectMany(File.ReadLines).Select(l => l.IndexOf(' ') is > 0 and var cut ? l[..cut] : l));

    public string Known(string text)
    {
        var words = text.Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            int start = 0, end = word.Length;
            while (start < end && !char.IsLetterOrDigit(word[start])) start++;
            while (end > start && !char.IsLetterOrDigit(word[end - 1])) end--;
            var core = word[start..end].Replace('’', '\'');
            if (core.Length == 0 || _words.Contains(core)) continue;
            words[i] = word[..start] + string.Join(' ', core.Split('-', '/', '_', '.').Where(p => p.Length > 0).Select(One)) + word[end..];
        }
        return string.Join(' ', words);
    }

    private string One(string word)
    {
        if (_words.Contains(word)) return word;
        if (word.EndsWith("'s", StringComparison.OrdinalIgnoreCase)) return One(word[..^2]) + (_words.Contains("s") ? "s" : "");
        // CPU, API: letter by letter.
        if (word.Length <= 5 && word.All(char.IsUpper)) return Letters(word);
        // InPrivate, GitHub
        for (int i = 1; i < word.Length; i++)
            if (char.IsUpper(word[i]) && char.IsLower(word[i - 1])) return One(word[..i]) + " " + One(word[i..]);
        return Parts(word) is { } parts ? string.Join(' ', parts) : Letters(word);
    }

    private static string Letters(string word) => string.Join(' ', word.Select(c => c.ToString().ToUpperInvariant()));

    /// <summary>The fewest known parts that make up the word; of those, the ones whose shortest part is longest.</summary>
    private List<string>? Parts(string word)
    {
        if (word.Length > Longest) return null;
        var best = new (int Count, int Short, int From)?[word.Length + 1];
        best[0] = (0, int.MaxValue, 0);
        for (int end = 1; end <= word.Length; end++)
            for (int from = 0; from < end; from++)
            {
                int length = end - from;
                if (best[from] is not { } before || length < 2 || !_words.Contains(word[from..end])) continue;
                var candidate = (Count: before.Count + 1, Short: Math.Min(before.Short, length), From: from);
                if (best[end] is not { } now || candidate.Count < now.Count || candidate.Count == now.Count && candidate.Short > now.Short) best[end] = candidate;
            }
        if (best[word.Length] is null) return null;
        var parts = new List<string>();
        for (int end = word.Length; end > 0; end = best[end]!.Value.From) parts.Insert(0, word[best[end]!.Value.From..end]);
        return parts;
    }
}
