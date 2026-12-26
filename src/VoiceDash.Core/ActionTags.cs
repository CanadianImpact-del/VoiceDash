using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Target is empty for actions that take none (a new tab in the browser in use, closing a tab).</summary>
public sealed record ActionTag(string Action, string Target, string? Browser = null);

/// <summary>
/// When Claude runs without tools (through Claude Code), it asks VoiceDash to act by writing tags such as
/// [[open: Paint]] or [[search: google earth | Edge]] in its reply. This finds those tags and removes them from
/// the spoken text.
/// </summary>
public static partial class ActionTags
{
    public const int MaxActions = 4;

    public const string Instructions =
        "You can act on the computer by writing tags on their own lines; VoiceDash carries them out in order. " +
        "[[open: exact app name]] opens an app from the list and [[close: exact app name]] closes one (VoiceDash asks the user to confirm, so don't ask yourself). " +
        "[[search: words]] searches the web with DuckDuckGo and [[website: site name or address]] opens a website; each opens in a new tab by itself. " +
        "To use a particular browser, add it after a bar: [[search: google earth | Edge]]; otherwise the browser the user has open is used. " +
        "[[new tab]] or [[new tab: Chrome]] opens an empty tab, and [[close tab]] closes the tab the user is on. " +
        "Only use app names from the list. You can't do anything else on the computer.";

    [GeneratedRegex(@"\[\[\s*(close\s*tab|new\s*tab|open|launch|close|search|website|go\s*to)\s*(?::\s*([^\]\r\n]{0,120}?))?\s*\]\]", RegexOptions.IgnoreCase)]
    private static partial Regex Tag();

    public static (string Spoken, IReadOnlyList<ActionTag> Actions) Extract(string reply)
    {
        var actions = new List<ActionTag>();
        var spoken = Tag().Replace(reply, m =>
        {
            var verb = Regex.Replace(m.Groups[1].Value.ToLowerInvariant(), @"\s+", "");
            var target = m.Groups[2].Value.Trim();
            string? browser = null;
            int bar = target.LastIndexOf('|');
            if (bar >= 0) { browser = Browsers.Find(target[(bar + 1)..]); target = target[..bar].Trim(); }

            var action = verb switch
            {
                "open" or "launch" => "launch_app",
                "close" => "close_app",
                "search" => "search",
                "website" or "goto" => "open_website",
                "newtab" => "new_tab",
                _ => "close_tab",
            };
            bool needsTarget = action is "launch_app" or "close_app" or "search" or "open_website";
            if (needsTarget && target.Length == 0) return m.Value; // not a usable tag: leave the text alone
            if (action == "new_tab") { browser ??= Browsers.Find(target); target = ""; }
            if (action == "close_tab") target = "";
            if (actions.Count < MaxActions) actions.Add(new ActionTag(action, target, browser));
            return " ";
        });
        spoken = string.Join(' ', spoken.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (spoken, actions);
    }
}
