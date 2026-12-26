using System.Text.RegularExpressions;

namespace VoiceDash.Core;

public static partial class AppNames
{
    [GeneratedRegex(@"\s+(?:v(?:ersion)?\s*)?\d+(?:\.\d+)+(?:\s*\(?(?:x64|x86|64-bit|32-bit)\)?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingVersion();

    /// <summary>The name people say: "Blender 5.3.1.0" -> "Blender". Names that are only a version stay as they are.</summary>
    public static string Spoken(string name)
    {
        var trimmed = TrailingVersion().Replace(name.Trim(), "").Trim();
        return trimmed.Length == 0 ? name.Trim() : trimmed;
    }
}
