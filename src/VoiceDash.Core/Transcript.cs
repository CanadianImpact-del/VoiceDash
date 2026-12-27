namespace VoiceDash.Core;

/// <summary>Cleans up what the speech-to-text model wrote.</summary>
public static class Transcript
{
    private static readonly HashSet<string> Greetings = ["hey", "hi", "hello", "ok", "okay", "oh", "a", "hay"];

    // What Whisper tends to "hear" in silence or noise.
    private static readonly HashSet<string> Phantoms =
        ["thank you",
            "thanks",
            "thanks for watching",
            "thank you for watching",
            "you",
            "bye",
            "bye bye",
            "so",
            "uh",
            "um",
            "hmm",
            "mm",
            "oh",
            "okay",
            "ok",
            "yeah",
            "the end",
            "silence",
            "music",
            "applause"];

    /// <summary>Removes the model's sound labels such as [BLANK_AUDIO] or (wind blowing).</summary>
    public static string RemoveTags(string text) =>
        string.Join(' ', System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*", " ")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>True when the text has no real words, or is one of the phrases the model invents from noise.</summary>
    public static bool IsPhantom(string? text)
    {
        var n = TextNormalizer.Normalize(RemoveTags(text ?? ""));
        return n.Length == 0 || Phantoms.Contains(n);
    }

    /// <summary>
    /// Removes a leading greeting and name ("Hey Claude, ...", "Dwayne, ...", or a near miss like "Duane").
    /// Returns the rest with its original casing and punctuation, or null when nothing is left.
    /// </summary>
    public static string? StripLeadingName(string text, IEnumerable<string> names)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int greetings = 0;
        while (greetings < words.Length - 1 && Greetings.Contains(Plain(words[greetings]))) greetings++;

        // The name may start right away ("hey jarvis" as the wake word) or after the greetings.
        for (int i = 0; i <= greetings; i++)
        {
            foreach (var name in names)
            {
                var nameWords = TextNormalizer.Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (nameWords.Length == 0 || i + nameWords.Length > words.Length) continue;
                var heard = string.Concat(words.Skip(i).Take(nameWords.Length).Select(Plain));
                var target = string.Concat(nameWords);
                if (heard.Length > 0 && Distance(heard, target) <= Allowed(target.Length))
                {
                    var rest = string.Join(' ', words.Skip(i + nameWords.Length)).TrimStart(',', '.', '!', '?', ':', ';', '-', ' ');
                    return rest.Length == 0 ? null : rest;
                }
            }
        }
        // No name found: keep everything (the greeting too, it may be part of what was said).
        return text.Trim().Length == 0 ? null : text.Trim();
    }

    /// <summary>
    /// Is the text addressed to one of the names ("Dwayne, open Notepad", "Hey Claude", a near miss like "Duane")?
    /// name is the one matched; rest is what follows, or null when the name was said on its own.
    /// </summary>
    public static bool TryAddressed(string text, IReadOnlyList<string> names, out string name, out string? rest)
    {
        name = "";
        rest = null;
        var clean = RemoveTags(text).Trim().TrimStart('-', '.', ',', '"', ' ');
        var words = clean.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int greetings = 0;
        while (greetings < words.Length - 1 && Greetings.Contains(Plain(words[greetings]))) greetings++;

        for (int i = 0; i <= Math.Min(greetings, 2); i++)
        {
            foreach (var candidate in names)
            {
                var nameWords = TextNormalizer.Normalize(candidate).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (nameWords.Length == 0 || i + nameWords.Length > words.Length) continue;
                var heard = string.Concat(words.Skip(i).Take(nameWords.Length).Select(Plain));
                var target = string.Concat(nameWords);
                // The wake word (first name) is unusual, so near misses count ("Duane"). For the others, without
                // "hey" in front only a close match counts: "cloud computing is..." isn't talking to Claude.
                int allowed = i > 0 || candidate == names[0] ? Allowed(target.Length) : Math.Min(1, Allowed(target.Length));
                if (heard.Length == 0 || Distance(heard, target) > allowed) continue;

                name = candidate;
                var after = string.Join(' ', words.Skip(i + nameWords.Length)).TrimStart(',', '.', '!', '?', ':', ';', '-', ' ');
                rest = after.Length == 0 || IsPhantom(after) ? null : after;
                return true;
            }
        }
        return false;
    }

    private static string Plain(string word) => TextNormalizer.Compact(word).Replace("'", "");

    private static int Allowed(int length) => length <= 3 ? 0 : length <= 5 ? 1 : 2;

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
