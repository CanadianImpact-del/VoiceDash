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
    public const int MaxActions = 5;

    public const string Instructions =
        "You can act on the user's computer by writing tags on their own lines; VoiceDash carries them out in order. " +
        "[[open: app name]] opens any app installed on the PC: the dashboard apps or anything in the Start menu, by its usual name. " +
        "[[close: app name]] closes a dashboard app (VoiceDash asks the user to confirm, so don't ask yourself). " +
        "[[search: words]] searches the web and [[website: site name or address]] opens a website, each in a new tab. " +
        "In the browser the user has open: [[new tab]], [[close tab]], [[switch tab: next]] (or previous, last, a number like 3, or words from the tab's title) " +
        "and [[scroll: down]] (or up, top, bottom); [[here: site]] loads a site in the current tab instead of a new one, and [[find: words]] finds words on the page. " +
        "[[site search: words]] uses the search box of the website in the current tab (Wikipedia, YouTube, a shop...). " +
        "To use a particular browser, add it after a bar, like [[search: google earth | Edge]]. " +
        "[[front: app name]] brings an open app's window to the front; [[fullscreen]], [[exit fullscreen]], [[maximize]] and [[minimize]] act on the window in front, " +
        "or on a named one like [[maximize: Blender]]. [[folder: downloads]] opens a folder (downloads, documents, desktop, pictures, music or videos), " +
        "and [[store: words]] searches the Microsoft Store. " +
        "[[spotify: play]] controls the Spotify app (or pause, next, previous, latest playlist, or the name of a playlist in the user's library); " +
        "it can't find songs or artists by name. " +
        "If the user asks VoiceDash to do something on the PC that none of these tags or its own commands can do (a timer, the volume, email...), " +
        "say in one short sentence that it can't do that yet and add [[feature: a short description of the feature]]; VoiceDash then offers to have it built. " +
        "Don't use it for questions you can answer yourself. " +
        "When the user asks about the page they're on, VoiceDash gives you its text with the question. " +
        "You can't click links or buttons, type into other forms, or open, read or change files; if asked, say so briefly. " +
        "The user can click in a box and say \"type ...\" to fill it in themselves.";

    [GeneratedRegex(@"\[\[\s*(close\s*tab|new\s*tab|switch\s*tab|site\s*search|feature|scroll|exit\s*full\s*screen|full\s*screen|maximi[sz]e|minimi[sz]e|front|folder|store|spotify|here|find|open|launch|close|search|website|go\s*to)\s*(?::\s*([^\]\r\n]{0,120}?))?\s*\]\]", RegexOptions.IgnoreCase)]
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
                "here" => "navigate_tab",
                "find" => "find_in_page",
                "sitesearch" => "site_search",
                "feature" => "offer_feature",
                "front" => "focus_app",
                "fullscreen" => "fullscreen",
                "exitfullscreen" => "exit_fullscreen",
                "maximize" or "maximise" => "maximize",
                "minimize" or "minimise" => "minimize",
                "folder" => "open_folder",
                "store" => "store_search",
                "spotify" => "spotify",
                _ => "close_tab",
            };
            bool needsTarget = action is "launch_app" or "close_app" or "search" or "open_website" or "switch_tab" or "scroll"
                or "navigate_tab" or "find_in_page" or "site_search" or "offer_feature" or "focus_app" or "open_folder" or "store_search" or "spotify";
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
