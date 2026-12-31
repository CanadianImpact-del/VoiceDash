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
        AnyOf(ToolRegistry.All) +
        @")\s*(?::\s*([^\]\r\n]{0," + ToolRegistry.MaxTagLength + @"}?))?\s*\]\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IEnumerable<string> Spellings(ToolDefinition tool) => [tool.Tag, .. tool.TagAliases];

    /// <summary>A pattern for their names.</summary>
    internal static string AnyOf(IEnumerable<ToolDefinition> tools) =>
        string.Join('|', tools.SelectMany(Spellings).OrderByDescending(t => t.Length).Select(t => string.Join(@"\s*", t.Split(' ').Select(Regex.Escape))));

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

/// <summary>
/// Reads a reply as it streams in: hands on the words as soon as they can't be part of a tag, and keeps the tags' actions
/// for when the reply is complete.
/// </summary>
public sealed class TagStream
{
    // Only the tags that describe something to build may be long, so that nothing else holds words back.
    private static readonly Regex Describes = new(@"^\[\[\s*(?:" + ActionTags.AnyOf(ToolRegistry.All.Where(t => t.Target?.Longest > ToolRegistry.MaxTargetLength)) + @")\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static int Longest(string held) => (Describes.IsMatch(held) ? ToolRegistry.MaxTagLength : ToolRegistry.MaxTargetLength) + 80;
    private readonly List<ActionTag> _actions = [];
    private string _held = "";

    public IReadOnlyList<ActionTag> Actions => _actions;

    public string Push(string delta)
    {
        _held += delta;
        var ready = new System.Text.StringBuilder();
        while (_held.Length > 0)
        {
            int start = _held.IndexOf('[');
            if (start < 0) start = _held.Length;
            // The space before a tag at the end isn't wanted, so spaces wait for what follows.
            int words = _held.AsSpan(0, start).TrimEnd().Length;
            ready.Append(_held, 0, words);
            if (start == _held.Length) { _held = _held[words..]; break; }
            var space = _held[words..start];
            _held = _held[start..];
            if (_held.Length == 1) { _held = space + _held; break; } // could become a tag
            if (_held[1] != '[') { ready.Append(space).Append('['); _held = _held[1..]; continue; }
            int end = _held.IndexOf("]]", StringComparison.Ordinal);
            int longest = Longest(_held);
            if (end < 0 && _held.Length <= longest) { _held = space + _held; break; } // not finished yet
            if (end < 0 || end > longest) { ready.Append(space).Append("[["); _held = _held[2..]; continue; }
            var (spoken, actions) = ActionTags.Extract(_held[..(end + 2)]);
            if (spoken.Length > 0) ready.Append(space).Append(spoken); // what looked like a tag but isn't one stays
            foreach (var action in actions) if (_actions.Count < ActionTags.MaxActions) _actions.Add(action);
            _held = _held[(end + 2)..];
        }
        return ready.ToString();
    }

    /// <summary>What's left when the reply ends.</summary>
    public string Flush()
    {
        var rest = _held.TrimEnd();
        _held = "";
        return rest;
    }
}
