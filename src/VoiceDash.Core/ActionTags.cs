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
        "You can act on the user's computer by writing tags on their own lines; VoiceDash carries them out in order. " +
        "[[open: app name]] opens any app installed on the PC: the dashboard apps or anything in the Start menu, by its usual name. " +
        "[[close: app name]] closes a dashboard app (VoiceDash asks the user to confirm, so don't ask yourself). " +
        "[[search: words]] searches the web and [[website: site name or address]] opens a website, each in a new tab. " +
        "In the browser the user has open: [[new tab]], [[close tab]], [[switch tab: next]] (or previous, last, a number like 3, or words from the tab's title) " +
        "and [[scroll: down]] (or up, top, bottom). To use a particular browser, add it after a bar, like [[search: google earth | Edge]]. " +
        "When the user asks about the page they're on, VoiceDash gives you its text with the question. " +
        "You can't type into pages, click links or buttons, fill in forms, or open or change files; if asked, say so briefly.";

    [GeneratedRegex(@"\[\[\s*(close\s*tab|new\s*tab|switch\s*tab|scroll|open|launch|close|search|website|go\s*to)\s*(?::\s*([^\]\r\n]{0,120}?))?\s*\]\]", RegexOptions.IgnoreCase)]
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
                "switchtab" => "switch_tab",
                "scroll" => "scroll",
                _ => "close_tab",
            };
            bool needsTarget = action is "launch_app" or "close_app" or "search" or "open_website" or "switch_tab" or "scroll";
            if (action == "scroll")
            {
                target = target.ToLowerInvariant() switch { "down" or "up" or "top" or "bottom" => target.ToLowerInvariant(), "end" => "bottom", _ => "" };
            }
            if (action == "switch_tab") target = target.ToLowerInvariant() switch { "back" => "previous", "first" => "1", var s => s };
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
