using System.Text.RegularExpressions;

namespace VoiceDash.Core;

public enum PageItemKind { Link, Button }

/// <summary>Something on a web page that can be clicked.</summary>
/// <param name="Address">Where a link goes; empty for a button.</param>
/// <param name="Handle">What the browser's side needs to find it again.</param>
public sealed partial record PageItem(string Name, PageItemKind Kind, string Address = "", bool OnScreen = true, object? Handle = null)
{
    [GeneratedRegex(@"^https?://(?:(?:[\w-]+\.)?youtube\.com/(?:watch\?|shorts/|live/)|youtu\.be/\w|(?:www\.)?vimeo\.com/\d|[^/?#]+/(?:[^?#]*/)?videos?/[^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VideoAddress();

    public bool IsVideo => Kind == PageItemKind.Link && VideoAddress().IsMatch(Address);

    /// <summary>A headline or a video: its words say what it's about, not what a click does.</summary>
    public bool IsTitle => IsVideo || (Kind == PageItemKind.Link && Address.StartsWith("http", StringComparison.OrdinalIgnoreCase) && TextNormalizer.Normalize(Name).Split(' ').Length > 6);

    public bool SameAs(PageItem other) => Name == other.Name && Kind == other.Kind && Address == other.Address;
}

/// <param name="Address">Null when the browser isn't showing a website.</param>
/// <param name="Items">In the order of the page.</param>
public sealed record PageView(WindowInfo Window, string Browser, Uri? Address, IReadOnlyList<PageItem> Items);

/// <summary>The page in the user's browser, as far as clicking needs it.</summary>
public interface IPageTarget
{
    /// <summary>Null when that browser has no window.</summary>
    PageView? Read(string? browser);
    /// <summary>Clicks it. False when that didn't work. Throws <see cref="InputRefusedException"/> when it may not.</summary>
    bool Click(PageView page, PageItem item);
}

/// <summary>Finds what the user means on a page, asks the policy about it by its real name, and clicks it.</summary>
public sealed class PageClicker(IPageTarget target)
{
    private static readonly string[] Ordinals = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth"];

    /// <summary>One click, which may first need the user's approval. Call the result again with the approved window.</summary>
    /// <param name="by">Asked again for each step, because the rules may have changed by then.</param>
    /// <param name="stop">Emergency stop. It counts until the moment before the click.</param>
    public Func<WindowInfo?, StepResult> Prepare(VoiceCommand what, Func<Asker> by, CancellationToken stop = default)
    {
        (PageItem Item, Uri Address)? asked = null;
        return approvedFor =>
        {
            if (what is { Target: null, Text: null, Detail: null })
                return new(StepStatus.Failed, "What should I click? Say its name, like “click Sign in”, or “click the first link”.");
            if (target.Read(what.Browser) is not { } page)
                return new(StepStatus.Failed, what.Browser is null ? "I don't see a browser window open." : $"I don't see {what.Browser} open.");
            if (page.Address is null) return new(StepStatus.Failed, $"I can only click on websites, and I don't see one in {page.Browser}.");

            var (item, problem) = Find(page.Items, what);
            if (approvedFor is not null && (item is null || asked is not { } was || page.Window.Handle != approvedFor.Handle || page.Address != was.Address || !item.SameAs(was.Item)))
                return new(StepStatus.Refused, "The page changed in the meantime, so I didn't click.");
            if (item is null) return new(StepStatus.Failed, problem);

            var decision = ActionPolicy.Decide(new PolicyRequest(PolicyAction.ClickPage, by(), page.Window, Text: item.IsTitle ? "" : item.Name));
            if (decision.Decision == PolicyDecision.Block) return new(StepStatus.Refused, decision.Reason);
            if (decision.Decision != PolicyDecision.Allow && approvedFor is null)
            {
                asked = (item, page.Address);
                return new(StepStatus.NeedsClick, $"Click “{Short(item.Name)}” on {PageRules.SiteName(page.Address)}. {decision.Reason}", page.Window, Action: PolicyAction.ClickPage);
            }
            stop.ThrowIfCancellationRequested(); // reading the page took a moment
            return target.Click(page, item) ? new(StepStatus.Done, $"Clicked “{Short(item.Name)}”.") : new(StepStatus.Failed, $"I found “{Short(item.Name)}”, but clicking it didn't work.");
        };
    }

    /// <summary>The one thing on the page that's meant, or why there isn't one, in words for the user.</summary>
    public static (PageItem? Item, string Problem) Find(IReadOnlyList<PageItem> items, VoiceCommand what)
    {
        var (name, kind, position) = (what.Target, what.Text, what.Detail);
        // "click sign in now": only part of the name when something on the page is called that.
        if (name is not null && name.EndsWith(" now", StringComparison.Ordinal) && !items.Any(i => Score(i.Name, name) > 0)) name = name[..^4];
        // What's on the screen comes first; the rest of the page after it.
        var all = items.Where(i => TextNormalizer.Normalize(i.Name).Length > 0).OrderByDescending(i => i.OnScreen).ToList();
        if (all.Count == 0) return (null, "I don't see anything to click on this page. It may still be loading.");

        // "last week" and "play video" can be names too.
        if (name is not null)
            foreach (var whole in new[] { kind is null ? null : $"{name} {kind}", position is null ? null : $"{OrdinalWord(position)} {name}" })
                if (whole is not null && Distinct(all.Where(i => Score(i.Name, whole) == 4)) is [var exact]) return (exact, "");

        var some = kind switch
        {
            "video" => all.Where(i => i.IsVideo).ToList(),
            "link" => all.Where(i => i.Kind == PageItemKind.Link).ToList(),
            "button" => all.Where(i => i.Kind == PageItemKind.Button).ToList(),
            _ => all,
        };
        // "Click the video" on a page that has one: its play button.
        if (kind == "video" && name is null && (some.Count == 0 || position is null)
            && all.FirstOrDefault(i => i.Kind == PageItemKind.Button && TextNormalizer.Normalize(i.Name).Split(' ')[0] == "play") is { } play) return (play, "");

        if (name is not null)
        {
            var best = Best(some, name);
            // Many links look like buttons, and the other way around.
            some = best.Count > 0 ? best : Best(all, name);
        }
        var found = Distinct(some);
        var called = name is null ? kind ?? "one" : name;
        if (found.Count == 0) return (null, name is null ? $"I don't see a {called} on this page." : $"I don't see “{name}” on this page.");

        if (position == "last") return (found.LastOrDefault(i => i.OnScreen) ?? found[^1], "");
        if (int.TryParse(position, out var n))
            return n <= found.Count ? (found[n - 1], "") : (null, $"I only see {found.Count} of those on this page.");
        if (found.Count == 1) return (found[0], "");

        var names = found.Select(i => Short(i.Name)).Distinct().ToList();
        var how = $"Say “click the first {called}”, or second, and so on.";
        if (name is null || names.Count == 1) return (null, $"I see {found.Count} of those. {how}");
        return (null, $"I see {found.Count} that match: {string.Join(", ", names.Take(3).Select(s => $"“{s}”"))}{(names.Count > 3 ? " and more" : "")}. {how}");
    }

    private static List<PageItem> Best(List<PageItem> items, string name)
    {
        var scored = items.Select(i => (Item: i, Score: Score(i.Name, name))).Where(s => s.Score > 0).ToList();
        if (scored.Count == 0) return [];
        int top = scored.Max(s => s.Score);
        return scored.Where(s => s.Score == top).Select(s => s.Item).ToList();
    }

    /// <summary>4: the same words. 3: starts with them. 2: has them together. 1: has them all. 0: no match.</summary>
    private static int Score(string name, string spoken)
    {
        string n = TextNormalizer.Normalize(name), s = TextNormalizer.Normalize(spoken);
        if (s.Length == 0) return 0;
        if (n == s || TextNormalizer.Compact(n) == TextNormalizer.Compact(s)) return 4; // "log in" and "Login"
        if (n.StartsWith(s + " ", StringComparison.Ordinal)) return 3;
        if ($" {n} ".Contains($" {s} ", StringComparison.Ordinal)) return 2;
        var words = n.Split(' ');
        return s.Split(' ').All(words.Contains) ? 1 : 0;
    }

    /// <summary>A picture and a title that go to the same place count as one, with the better name.</summary>
    private static List<PageItem> Distinct(IEnumerable<PageItem> items)
    {
        var result = new List<PageItem>();
        foreach (var item in items)
        {
            int same = item.Kind == PageItemKind.Link && item.Address.Length > 0 ? result.FindIndex(r => r.Kind == PageItemKind.Link && r.Address == item.Address) : -1;
            if (same < 0) result.Add(item);
            else if (NameWorth(item) > NameWorth(result[same])) result[same] = item;
        }
        return result;
    }

    // A video's picture is often called by its length: "12:34", "12 minutes, 34 seconds".
    private static int NameWorth(PageItem i) => (i.OnScreen ? 2000 : 0) + (char.IsDigit(i.Name.TrimStart()[0]) ? 0 : 1000) + Math.Min(i.Name.Length, 999);

    private static string OrdinalWord(string position) => int.TryParse(position, out var n) && n >= 1 && n <= Ordinals.Length ? Ordinals[n - 1] : position;

    private static string Short(string name)
    {
        name = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length > 80 ? name[..77] + "…" : name;
    }
}
