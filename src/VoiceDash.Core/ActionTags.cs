using System.Text.RegularExpressions;

namespace VoiceDash.Core;

public sealed record ActionTag(string Action, string Target);

/// <summary>
/// When Claude runs without tools (through Claude Code), it asks for an app to be opened or closed by writing
/// [[open: App name]] or [[close: App name]] in its reply. This finds those tags and removes them from the spoken text.
/// </summary>
public static partial class ActionTags
{
    public const string Instructions =
        "To open an app from the list, write [[open: exact app name]] on its own line; to close one, write [[close: exact app name]]. " +
        "VoiceDash does it and asks the user to confirm before closing, so don't ask for confirmation yourself. " +
        "Only use names from the list. You can't do anything else on the computer.";

    [GeneratedRegex(@"\[\[\s*(open|launch|close)\s*:\s*([^\]\s][^\]\r\n]{0,79}?)\s*\]\]", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    public static (string Spoken, IReadOnlyList<ActionTag> Actions) Extract(string reply)
    {
        var actions = new List<ActionTag>();
        var spoken = Tag().Replace(reply, m =>
        {
            var verb = m.Groups[1].Value.ToLowerInvariant();
            if (actions.Count < 3) actions.Add(new ActionTag(verb == "close" ? "close_app" : "launch_app", m.Groups[2].Value));
            return " ";
        });
        spoken = string.Join(' ', spoken.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (spoken, actions);
    }
}
