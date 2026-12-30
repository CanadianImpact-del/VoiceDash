using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Takes words and secrets out of VoiceDash's log files.</summary>
public static partial class LogCleaner
{
    [GeneratedRegex("\".*\"", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();
    [GeneratedRegex(@"[“].*?[”]", RegexOptions.CultureInvariant)]
    private static partial Regex CurlyQuoted();
    [GeneratedRegex(@"(?<site>\bhttps?://[^\s/?#""']+)[^\s""']*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WebAddress();
    // What Claude Code answered or printed, which older versions wrote down in full.
    [GeneratedRegex(@"(?<keep>\bexit -?\d+:).*?(?=\r?\n   at |\r?\n\[|\z)", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ProgramOutput();

    /// <summary>A line of voice.log without the words that were heard, which are in quotes.</summary>
    public static string WithoutWords(string line) => Quoted().Replace(line, "(words removed)");

    /// <summary>Text for errors.log: no page addresses beyond the site, nothing quoted from the user, no secrets.</summary>
    public static string ForErrorLog(string text, SecretFilter filter)
    {
        try
        {
            text = ProgramOutput().Replace(text, m => m.Groups["keep"].Value + " (output removed)");
            text = CurlyQuoted().Replace(text, "(words removed)");
            text = WebAddress().Replace(text, m => m.Groups["site"].Value + "/");
        }
        catch (RegexMatchTimeoutException) { return $"[{SecretFilter.Unchecked} removed]"; }
        return filter.Clean(text).Text;
    }
}
