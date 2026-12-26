namespace VoiceDash.Core;

/// <summary>An app or shortcut on the dashboard.</summary>
public sealed record AppEntry(
    string Name,
    string Path,
    IReadOnlyList<string>? Aliases = null,
    string? Arguments = null)
{
    /// <summary>The name plus every alias, the phrases a user can say.</summary>
    public IEnumerable<string> SpokenNames()
    {
        yield return Name;
        if (Aliases is null) yield break;
        foreach (var alias in Aliases)
        {
            if (!string.IsNullOrWhiteSpace(alias)) yield return alias;
        }
    }
}

public enum CommandKind
{
    None,
    Launch,
    Close,
    ShowDashboard,
    HideDashboard,
    NewConversation,
    Confirm,
    Deny,
    AskClaude,
    Time,
    Date,
    /// <summary>Target is the place, or null for the user's home city.</summary>
    Weather,
    /// <summary>Target is the search words, or null for "search this" (use the clipboard).</summary>
    Search,
}

/// <summary>What a spoken phrase asks for. Target is the app name, place or search words; Text is the question for Claude.</summary>
public sealed record VoiceCommand(CommandKind Kind, string? Target = null, string? Text = null)
{
    public static readonly VoiceCommand Nothing = new(CommandKind.None);
}
