using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Prepares Claude's replies for text-to-speech.</summary>
public static partial class SpeechText
{
    [GeneratedRegex(@"```.*?```", RegexOptions.Singleline)] private static partial Regex CodeBlock();
    [GeneratedRegex(@"\[([^\]]+)\]\((?:[^)]+)\)")] private static partial Regex MarkdownLink();
    [GeneratedRegex(@"https?://\S+")] private static partial Regex Url();
    [GeneratedRegex(@"^\s{0,3}(?:#{1,6}\s+|[-*+]\s+|\d+[.)]\s+|>\s?)", RegexOptions.Multiline)] private static partial Regex LinePrefix();
    [GeneratedRegex(@"(\*\*|__|\*|_|`|~~)")] private static partial Regex Emphasis();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();

    /// <summary>Removes markdown so the voice doesn't read out asterisks, hashes or long URLs.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var s = CodeBlock().Replace(text, " (code shown on screen) ");
        s = MarkdownLink().Replace(s, "$1");
        s = Url().Replace(s, "a link on screen");
        s = LinePrefix().Replace(s, string.Empty);
        s = Emphasis().Replace(s, string.Empty);
        return Whitespace().Replace(s, " ").Trim();
    }
}

/// <summary>Cuts a streamed reply into sentences, so speech can start before Claude finishes.</summary>
public sealed class SentenceChunker
{
    private static readonly HashSet<string> Abbreviations =
        ["e.g", "i.e", "etc", "mr", "mrs", "ms", "dr", "vs", "st", "no", "approx"];

    private readonly StringBuilder _buffer = new();

    public IReadOnlyList<string> Push(string? delta)
    {
        var done = new List<string>();
        if (string.IsNullOrEmpty(delta)) return done;
        _buffer.Append(delta);

        int start = 0;
        var text = _buffer.ToString();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool boundary =
                c == '\n' ||
                (c is '.' or '!' or '?' && i + 1 < text.Length && char.IsWhiteSpace(text[i + 1]) && !IsAbbreviation(text, start, i));
            if (!boundary) continue;

            var sentence = text[start..(i + 1)].Trim();
            if (sentence.Length > 0) done.Add(sentence);
            start = i + 1;
        }

        _buffer.Clear();
        _buffer.Append(text[start..]);
        return done;
    }

    /// <summary>Whatever is left when the stream ends, or null.</summary>
    public string? Flush()
    {
        var rest = _buffer.ToString().Trim();
        _buffer.Clear();
        return rest.Length == 0 ? null : rest;
    }

    private static bool IsAbbreviation(string text, int start, int dotIndex)
    {
        if (text[dotIndex] != '.') return false;
        int wordStart = dotIndex;
        while (wordStart > start && !char.IsWhiteSpace(text[wordStart - 1])) wordStart--;
        var word = text[wordStart..dotIndex].TrimStart('(', '"', '\'').ToLowerInvariant();
        return Abbreviations.Contains(word);
    }
}
