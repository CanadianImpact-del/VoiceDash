using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>What a morning brief is made from. Each part says whether it was found, empty, or couldn't be checked.</summary>
public sealed record BriefFacts(DateOnly Day, DateTimeOffset Now, Fact<CalendarDay> Calendar, Fact<WeatherFact> Weather, Fact<GitHubStatus> GitHub,
    Fact<IReadOnlyList<RepoActivity>> Git, IReadOnlyList<string> Reminders, Fact<IReadOnlyList<Headline>> News);

public sealed record BriefLine(string Text, string Link = "");

/// <param name="Spoken">The short version. The lines are all of it.</param>
public sealed record BriefSection(string Id, string Title, string Spoken, IReadOnlyList<BriefLine> Lines);

/// <summary>
/// The morning brief. Code puts it together from the facts, in the order of what needs doing first, so nothing in it is made
/// up, and no model sees it.
/// </summary>
public sealed record Brief(DateOnly Day, DateTimeOffset At, IReadOnlyList<BriefSection> Sections, IReadOnlyList<string> NotChecked, IReadOnlyList<string> NotSetUp)
{
    /// <summary>About 50 seconds at a normal pace.</summary>
    public const int MostWords = 130;
    private const int MostSpoken = 3;

    public static Brief Build(BriefFacts f)
    {
        var sections = new List<BriefSection>();
        void Add(string id, string title, string spoken, IEnumerable<BriefLine> lines) { if (lines.ToList() is { Count: > 0 } all) sections.Add(new(id, title, spoken, all)); }

        if (f.GitHub.Data is { } hub)
        {
            Add("ci", "Failed builds", $"{Count(hub.FailedRuns.Count, "build is", "builds are")} failing: {Few(hub.FailedRuns.Select(r => $"{Short(r.Workflow)} in {Short(r.Project)}"))}.",
                hub.FailedRuns.Select(r => new BriefLine($"{r.Project}: {r.Workflow} on {r.Branch}", r.Link)));
            Add("reviews", "Waiting for your review", $"{Count(hub.ReviewsWaitingForOwner.Count, "pull request is", "pull requests are")} waiting for your review: {Few(hub.ReviewsWaitingForOwner.Select(p => Short(p.Title)))}.",
                hub.ReviewsWaitingForOwner.Select(p => new BriefLine($"{p.Project} #{p.Number}: {p.Title}", p.Link)));
        }
        Add("reminders", "Reminders", $"Remember: {Few(f.Reminders.Select(r => Short(r)), "; ")}.", f.Reminders.Select(r => new BriefLine(r)));
        if (f.Calendar.Data is { } day)
        {
            var toCome = day.Events.Where(e => e.AllDay || e.End > f.Now || e.End == e.Start && e.Start >= f.Now).ToList();
            Add("calendar", "Calendar", toCome.Count == 0 ? "Nothing more is in your calendar today." :
                $"You have {Count(toCome.Count, "thing", "things")} in your calendar: {Few(toCome.Select(e => e.AllDay ? $"{Short(e.Title)}, all day" : $"{Short(e.Title)} at {Clock(e.Start)}"))}.",
                day.Events.Select(e => new BriefLine($"{e.Time}: {e.Title}{(e.Location is { } l ? $" ({l})" : "")}")));
        }
        if (f.Weather.Data is { } weather) Add("weather", "Weather", Short(weather.Report, 160), [new(weather.Report)]);
        if (f.News.Data is { } news) Add("news", "News", Say(news), news.Select(h => new BriefLine(h.Title, h.Link)));
        // Open pull requests of the owner's own projects only need a look, so they're on the dashboard and not spoken.
        if (f.GitHub.Data is { } h) Add("pulls", "Open pull requests", "", h.OpenPullRequests.Select(p => new BriefLine($"{p.Project} #{p.Number}: {p.Title}", p.Link)));
        if (f.Git.Data is { } repos)
        {
            var worked = repos.Where(r => r.Commits.Count > 0).ToList();
            Add("commits", "Your last working day", $"Last time you made {(worked.Any(r => r.Commits.Count >= GitSource.MostCommits) ? "at least " : "")}{Count(worked.Sum(r => r.Commits.Count), "commit", "commits")} in {Few(worked.Select(r => Short(r.Project)))}.",
                worked.SelectMany(r => r.Commits.Take(10).Select(c => new BriefLine($"{r.Project}: {c.Subject}"))));
            Add("changes", "Not committed yet", "", repos.Where(r => r.UncommittedCount > 0).Select(r => new BriefLine($"{r.Project}: {Count(r.UncommittedCount, "file", "files")}{(r.Branch is { } b ? $" on {b}" : "")}")));
        }

        (string Name, FactStatus Status, string? Problem)[] all =
            [("your calendar", f.Calendar.Status, f.Calendar.Problem), ("the weather", f.Weather.Status, f.Weather.Problem), ("the news", f.News.Status, f.News.Problem), ("GitHub", f.GitHub.Status, f.GitHub.Problem), ("your projects", f.Git.Status, f.Git.Problem)];
        return new Brief(f.Day, f.Now, sections, [.. all.Where(a => a.Status == FactStatus.CouldNotCheck || a.Status != FactStatus.TurnedOff && a.Problem is not null).Select(a => a.Problem ?? $"I couldn't check {a.Name}.")],
            [.. all.Where(a => a.Status == FactStatus.TurnedOff).Select(a => a.Problem ?? a.Name)]);
    }

    /// <summary>What's read out: no more than about 55 seconds, and it says what's left out and what couldn't be checked.</summary>
    public string Spoken
    {
        get
        {
            var hour = At.Hour;
            var parts = new List<string> { hour < 12 ? "Good morning." : hour < 18 ? "Good afternoon." : "Good evening." };
            var missing = NotChecked.Count == 0 ? "" : NotChecked.Count == 1 ? NotChecked[0] : $"{NotChecked.Count} things couldn't be checked. They're on the dashboard.";
            int room = MostWords - Words(missing) - 8;
            var said = Sections.Where(s => s.Spoken.Length > 0).ToList();
            bool cut = false;
            foreach (var s in said)
                if (Words(s.Spoken) is var n && n <= room) { parts.Add(s.Spoken); room -= n; } else cut = true;
            if (said.Count == 0) parts.Add(NotChecked.Count > 0 ? "I have nothing else for you." : "There's nothing that needs you today.");
            if (missing.Length > 0) parts.Add(missing);
            if (cut) parts.Add("There's more on the dashboard.");
            return string.Join(" ", parts);
        }
    }

    /// <summary>One section in full, for "tell me more about...". Null when nothing in the brief fits.</summary>
    public string? More(string about)
    {
        var words = Memory.Stems(about);
        if (words.Count == 0) return null;
        var names = new Dictionary<string, string>
        {
            ["ci"] = "build builds failing failed failure ci github workflow",
            ["reviews"] = "review reviews pull request requests pr prs",
            ["reminders"] = "reminder reminders",
            ["calendar"] = "calendar meeting meetings appointment appointments schedule day events event",
            ["weather"] = "weather rain forecast",
            ["news"] = "news headline headlines cbc story stories",
            ["pulls"] = "pull request requests pr prs",
            ["commits"] = "commit commits work yesterday",
            ["changes"] = "uncommitted changes files",
        };
        var section = Sections.FirstOrDefault(s => words.IsSubsetOf(Memory.Stems(names[s.Id] + " " + s.Title)));
        var lines = section?.Lines ?? [.. Sections.SelectMany(s => s.Lines).Where(l => words.IsSubsetOf(Memory.Stems(l.Text)))];
        if (lines.Count == 0) return null;
        return $"{(section is null ? "" : section.Title + ". ")}{string.Join(". ", lines.Take(8).Select(l => l.Text.TrimEnd('.')))}.{(lines.Count > 8 ? $" And {lines.Count - 8} more, on the dashboard." : "")}";
    }

    public string Markdown
    {
        get
        {
            var sb = new StringBuilder($"# Brief for {Day.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture)}\n");
            foreach (var s in Sections)
            {
                sb.Append($"\n## {s.Title}\n\n");
                foreach (var l in s.Lines) sb.Append($"- {WikiTidy.Escape(l.Text)}{(l.Link.Length > 0 ? $" ([open]({l.Link}))" : "")}\n");
            }
            if (Sections.Count == 0) sb.Append("\nNothing needs you today.\n");
            if (NotChecked.Count > 0) sb.Append($"\n## Couldn't be checked\n\n{string.Concat(NotChecked.Select(n => $"- {WikiTidy.Escape(n)}\n"))}");
            return sb.ToString();
        }
    }

    // ---------- reminders from memory ----------

    /// <summary>The owner's notes that are about today: a date, "tomorrow" said yesterday, or the priority named at the last wrap-up.</summary>
    public static IReadOnlyList<string> FromMemory(IEnumerable<MemoryNote> notes, DateOnly today)
    {
        var month = today.ToString("MMMM", CultureInfo.InvariantCulture);
        var date = new Regex($@"\b(?:{month} {today.Day}(?:st|nd|rd|th)?|{today.Day}(?:st|nd|rd|th)?(?: of)? {month})\b(?:,? (?<y>\d{{4}}))?|\b{today:yyyy-MM-dd}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var found = new List<string>();
        bool priority = false;
        foreach (var n in notes.Where(n => n.IsOwners).OrderByDescending(n => n.At))
        {
            var saved = DateOnly.FromDateTime(n.At.LocalDateTime);
            int ago = today.DayNumber - saved.DayNumber;
            if (n.Text.StartsWith("Priority for tomorrow", StringComparison.OrdinalIgnoreCase))
            {
                if (priority || saved >= today || saved < Period.LastWorkingDay(today)) continue;
                priority = true;
                found.Insert(0, "your priority today: " + n.Text[(n.Text.IndexOf(':') + 1)..].Trim());
            }
            else if (date.Match(n.Text) is { Success: true } m)
            {
                bool every = Regex.IsMatch(n.Text, @"\b(?:birthday|born|anniversary|every year)\b", RegexOptions.IgnoreCase);
                if (every || !m.Groups["y"].Success || m.Groups["y"].Value == today.Year.ToString(CultureInfo.InvariantCulture)) if (every || ago <= 366) found.Add(n.Text);
            }
            else if (ago == 1 && Regex.IsMatch(n.Text, @"\btomorrow\b", RegexOptions.IgnoreCase) ||
                ago is >= 1 and <= 6 && Regex.IsMatch(n.Text, $@"\b(?:on|this|next|by) {today.DayOfWeek}\b", RegexOptions.IgnoreCase)) found.Add(n.Text);
        }
        return found;
    }

    // ---------- words ----------

    private static int Words(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
    private static string Clock(DateTimeOffset t) => t.ToString(t.Minute == 0 ? "h tt" : "h:mm tt", CultureInfo.InvariantCulture);
    private static string Short(string s) => Short(s, 60);
    private static string Short(string s, int max)
    {
        s = s.Trim().TrimEnd('.');
        if (s.Length <= max) return s + (max > 100 ? "." : "");
        int cut = s.LastIndexOf(' ', max);
        return s[..(cut > max / 2 ? cut : max)].TrimEnd(',', ' ') + (max > 100 ? "." : "");
    }
    /// <summary>A headline, cut later than other titles: half of one can say something else.</summary>
    /// <summary>The first few, one after the other.</summary>
    public static string Say(IEnumerable<Headline> news) => $"In the news from CBC: {string.Join(" ", news.Take(MostSpoken).Select(h => Sentence(h.Title)))}";

    private static string Sentence(string s) => s.Length <= 140 && s[^1] is '?' or '!' ? s : Short(s, 140);
    private static string Few(IEnumerable<string> items, string between = ", ")
    {
        var all = items.ToList();
        return string.Join(between, all.Take(MostSpoken)) + (all.Count > MostSpoken ? $", and {all.Count - MostSpoken} more" : "");
    }
}
