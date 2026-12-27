using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Target is empty for actions that take none (a new tab in the browser in use, closing a tab).</summary>
public sealed record ActionTag(string Action, string Target, string? Browser = null);

/// <summary>
/// When Claude runs without tools (through Claude Code), it asks VoiceDash to act by writing tags such as
/// [[open: Paint]] or [[search: google earth | Edge]] in its reply. This finds those tags and removes them from
/// the spoken text. The tags themselves are listed in <see cref="ToolRegistry"/>.
/// </summary>
public static class ActionTags
{
    public const int MaxActions = 5;

    private static readonly Dictionary<string, ToolDefinition> ByTag = ToolRegistry.All
        .SelectMany(tool => Spellings(tool).Select(tag => (Tag: Squeeze(tag), Tool: tool)))
        .DistinctBy(t => t.Tag) // "fullscreen" and "full screen"
        .ToDictionary(t => t.Tag, t => t.Tool);

    // Longest first, so "close tab" isn't read as "close". Spaces inside a tag's name are optional.
    private static readonly Regex Tag = new(
        @"\[\[\s*(" +
        string.Join('|', ToolRegistry.All.SelectMany(Spellings).OrderByDescending(t => t.Length)
            .Select(t => string.Join(@"\s*", t.Split(' ').Select(Regex.Escape)))) +
        @")\s*(?::\s*([^\]\r\n]{0," + ToolRegistry.MaxTargetLength + @"}?))?\s*\]\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IEnumerable<string> Spellings(ToolDefinition tool) => [tool.Tag, .. tool.TagAliases ?? []];

    private static string Squeeze(string tag) => Regex.Replace(tag.ToLowerInvariant(), @"\s+", "");

    public static (string Spoken, IReadOnlyList<ActionTag> Actions) Extract(string reply)
    {
        var actions = new List<ActionTag>();
        var spoken = Tag.Replace(reply, m =>
        {
            var tool = ByTag[Squeeze(m.Groups[1].Value)];
            var target = m.Groups[2].Value.Trim();
            string? browser = null;
            int bar = target.LastIndexOf('|');
            if (bar >= 0) { browser = Browsers.Find(target[(bar + 1)..]); target = target[..bar].Trim(); }
            // A tag with nothing to act on may name the browser directly: [[new tab: Firefox]].
            if (tool.Name == "new_tab") browser ??= Browsers.Find(target);

            var check = ToolRegistry.Check(new ActionTag(tool.Name, target, browser));
            if (!check.Ok) return m.Value; // not a usable tag: leave the text alone
            if (actions.Count < MaxActions) actions.Add(check.Action!);
            return " ";
        });
        spoken = string.Join(' ', spoken.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (spoken, actions);
    }
}
