using System.Runtime.CompilerServices;

namespace VoiceDash.Core;

/// <summary>
/// How long one search pattern may take. Most of them read what others wrote or said, and there are texts that keep a pattern busy for hours.
/// After this it gives up with a RegexMatchTimeoutException, so that something fails with a message instead of never ending.
/// </summary>
public static class PatternLimit
{
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(1);

    /// <summary>Has to run before the first pattern is used: .NET looks at it once. The program has patterns of its own, so it calls this too.</summary>
#pragma warning disable CA2255 // Meant for programs, because a library would change it for everybody. This one is only used by VoiceDash.
    [ModuleInitializer]
#pragma warning restore CA2255
    public static void Set() => AppContext.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", Longest);
}
