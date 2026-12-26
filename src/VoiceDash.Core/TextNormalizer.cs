using System.Text;

namespace VoiceDash.Core;

/// <summary>Turns recognizer output into a comparable form: lower case, no punctuation, single spaces.</summary>
public static class TextNormalizer
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var sb = new StringBuilder(text.Length);
        bool lastWasSpace = true;
        foreach (var raw in text)
        {
            var c = raw switch
            {
                '\u2019' or '\u2018' => '\'',
                _ => char.ToLowerInvariant(raw),
            };

            // Keep letters, digits, apostrophes (don't) and + # (Notepad++, C#).
            if (char.IsLetterOrDigit(c) || c is '\'' or '+' or '#')
            {
                sb.Append(c);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        return sb.ToString().Trim().Trim('\'').Trim();
    }

    /// <summary>Normalized text with spaces removed, so "VS Code" equals "vscode".</summary>
    public static string Compact(string? text) => Normalize(text).Replace(" ", string.Empty);
}
