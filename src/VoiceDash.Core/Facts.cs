using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Whether something was found. Nothing found is an answer; not being able to check isn't.</summary>
public enum FactStatus { Found, NothingFound, CouldNotCheck, TurnedOff }

/// <summary>What a source knows, or why it couldn't be checked, in words for the user.</summary>
public sealed record Fact<T>(FactStatus Status, T? Data, string? Problem = null) where T : class
{
    public static Fact<T> NotChecked(string why) => new(FactStatus.CouldNotCheck, null, why);
    public static Fact<T> Off(string why) => new(FactStatus.TurnedOff, null, why);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // it's text for a model, not for a page
    };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

public static class Fact
{
    /// <summary>Found, or nothing found when the list is empty.</summary>
    /// <param name="problem">A part that couldn't be checked.</param>
    public static Fact<IReadOnlyList<T>> List<T>(IReadOnlyList<T> items, string? problem = null) =>
        new(items.Count > 0 ? FactStatus.Found : problem is null ? FactStatus.NothingFound : FactStatus.CouldNotCheck, items, problem);
}

public sealed record Commit(string Id, DateTimeOffset At, string Subject);
public sealed record RepoActivity(string Project, string? Branch, int Ahead, int Behind, IReadOnlyList<string> UncommittedFiles, int UncommittedCount, IReadOnlyList<Commit> Commits);
public sealed record WorkflowRun(string Project, string Workflow, string Branch, string Result, DateTimeOffset At, string Link);
public sealed record PullRequest(string Project, int Number, string Title, string Link, string? Author = null);
public sealed record GitHubStatus(IReadOnlyList<WorkflowRun> FailedRuns, IReadOnlyList<WorkflowRun> LastRuns, IReadOnlyList<PullRequest> OpenPullRequests, IReadOnlyList<PullRequest> ReviewsWaitingForOwner);
public sealed record CalendarDay(DateOnly Day, IReadOnlyList<CalendarItem> Events, int NotUnderstood);
/// <param name="Time">"all day", or like "9:00 AM to 9:30 AM".</param>
public sealed record CalendarItem(string Title, string Time, [property: JsonIgnore] DateTimeOffset Start, [property: JsonIgnore] DateTimeOffset End, [property: JsonIgnore] bool AllDay, string? Location = null);
public sealed record WeatherFact(string Report);
public sealed record HistoryCounts(string Period, int Requests, int ByVoice, IReadOnlyDictionary<string, int> AnsweredBy, IReadOnlyDictionary<string, int> ToolsUsed, int ToolsFailed, int Approved, int NotApproved);

/// <summary>A stretch of time as people say it.</summary>
public static class Period
{
    private static readonly Regex Words = new(@"\b(?:last working day|yesterday|today|this week|last week|the last (?<n>\d{1,2}) days)\b", RegexOptions.CultureInvariant);
    private static readonly Regex Edges = new(@"^(?:(?:in|for|since|of|on|the)\b\s*)+|(?:\s*\b(?:in|for|since|of|on|from|the))+$", RegexOptions.CultureInvariant);

    /// <summary>Splits "voicedash this week" into the start of the time meant and the rest. Without a time: the last working day.</summary>
    public static (DateTimeOffset Since, string Project) Read(string text, DateTimeOffset now)
    {
        var said = TextNormalizer.Normalize(text);
        var today = now.Date;
        DateTime since = LastWorkingDay(DateOnly.FromDateTime(today)).ToDateTime(default);
        var m = Words.Match(said);
        if (m.Success)
            since = m.Value switch
            {
                "today" => today,
                "yesterday" => today.AddDays(-1),
                "this week" => today.AddDays(-(((int)today.DayOfWeek + 6) % 7)),
                "last week" => today.AddDays(-(((int)today.DayOfWeek + 6) % 7) - 7),
                _ when m.Groups["n"].Success => today.AddDays(-int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)),
                _ => since,
            };
        var rest = Edges.Replace(Regex.Replace(Words.Replace(said, " ").Trim(), @"\s+", " "), "").Trim();
        return (new DateTimeOffset(since, TimeZoneInfo.Local.GetUtcOffset(since)), rest);
    }

    private static readonly Regex Past = new(@"\b(?:earlier today|today|yesterday|this week|last week|(?:the |in the )?last (?<n>\d{1,3}) days|(?:on |last )?(?<day>monday|tuesday|wednesday|thursday|friday|saturday|sunday))$", RegexOptions.CultureInvariant);

    /// <summary>Splits "the capital of Peru last week" into the days meant and the rest. Without a time there are no limits.</summary>
    public static (DateTimeOffset? Since, DateTimeOffset? Until, string About) Span(string text, DateTimeOffset now)
    {
        var said = TextNormalizer.Normalize(text);
        if (Past.Match(said) is not { Success: true } m) return (null, null, said);
        var today = now.LocalDateTime.Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var (since, until) = m.Value switch
        {
            "today" or "earlier today" => (today, today.AddDays(1)),
            "yesterday" => (today.AddDays(-1), today),
            "this week" => (monday, today.AddDays(1)),
            "last week" => (monday.AddDays(-7), monday),
            _ when m.Groups["n"].Success => (today.AddDays(-int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)), today.AddDays(1)),
            // The last one before today: on a Tuesday, "on Tuesday" is a week ago.
            _ => Enumerable.Range(1, 7).Select(i => today.AddDays(-i)).First(d => d.DayOfWeek.ToString().Equals(m.Groups["day"].Value, StringComparison.OrdinalIgnoreCase)) is var d ? (d, d.AddDays(1)) : default,
        };
        DateTimeOffset At(DateTime d) => new(d, TimeZoneInfo.Local.GetUtcOffset(d));
        return (At(since), At(until), said[..m.Index].Trim());
    }

    /// <summary>On a Monday that's Friday.</summary>
    public static DateOnly LastWorkingDay(DateOnly today)
    {
        var day = today.AddDays(-1);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(-1);
        return day;
    }
}

/// <summary>Runs Git and GitHub's gh without a window or a shell, and gives what they printed. Null when it isn't on this PC.</summary>
public interface ICommandRunner
{
    Task<CommandOutput?> GitAsync(Permit permit, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct);
    Task<CommandOutput?> GitHubAsync(Permit permit, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct);
}

public sealed record CommandOutput(int ExitCode, string Output, string Errors, bool TimedOut = false);

/// <summary>What happened in the repositories the owner chose. Only reads, and never lets a repository's own settings run a program.</summary>
public sealed class GitSource(ICommandRunner run)
{
    public const int MostFiles = 20, MostCommits = 30, MostRepos = 20;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);

    // A repository can name programs for hooks, watching files, showing differences, paging and checking signatures.
    private static readonly string[] Safe =
    [
        "--no-pager", "--no-optional-locks", "-c", "core.hooksPath=NUL", "-c", "core.fsmonitor=false", "-c", "core.pager=cat", "-c", "diff.external=",
        "-c", "log.showSignature=false", "-c", "core.sshCommand=false", "-c", "credential.helper=", "-c", "protocol.allow=never", "-c", "core.quotePath=false",
    ];
    private static readonly Dictionary<string, string?> Environment = new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GIT_OPTIONAL_LOCKS"] = "0",
        ["GIT_PAGER"] = "cat",
        ["GIT_EXTERNAL_DIFF"] = null,
        ["GIT_DIR"] = null,
        ["GIT_WORK_TREE"] = null,
        ["GIT_CONFIG_PARAMETERS"] = null,
        ["GIT_CONFIG_COUNT"] = null,
        ["GIT_TRACE"] = null,
    };

    private Task<CommandOutput?> Git(Permit permit, string folder, CancellationToken ct, params string[] arguments) =>
        run.GitAsync(permit.Again(), [.. Safe, "-C", folder, .. arguments], Environment, Patience, ct);

    /// <param name="project">A part of a folder's name, or "" for all.</param>
    public async Task<Fact<IReadOnlyList<RepoActivity>>> ActivityAsync(Permit permit, IReadOnlyList<string> folders, string project, DateTimeOffset since, CancellationToken ct)
    {
        if (folders.Count == 0) return Fact<IReadOnlyList<RepoActivity>>.Off("No project folders are chosen in Settings.");
        var chosen = Choose(folders, project);
        if (chosen.Count == 0) return Fact<IReadOnlyList<RepoActivity>>.NotChecked($"None of the projects chosen in Settings is called {project}.");
        var results = await Task.WhenAll(chosen.Take(MostRepos).Select(f => OneAsync(permit, f, since, ct)));
        var problems = results.Where(r => r.Problem is not null).Select(r => r.Problem!).Distinct().ToList();
        var found = results.Where(r => r.Repo is not null).Select(r => r.Repo!).ToList();
        // With everything quiet the branch still is worth knowing for a named project.
        if (project.Length == 0) found.RemoveAll(r => r.Commits.Count == 0 && r.UncommittedCount == 0);
        return Fact.List(found, problems.Count > 0 ? string.Join(" ", problems) : null);
    }

    public static string NameOf(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));

    public static IReadOnlyList<string> Choose(IReadOnlyList<string> folders, string project)
    {
        var want = TextNormalizer.Compact(project);
        if (want.Length == 0) return folders;
        var exact = folders.Where(f => TextNormalizer.Compact(NameOf(f)) == want).ToList();
        return exact.Count > 0 ? exact : [.. folders.Where(f => TextNormalizer.Compact(NameOf(f)).Contains(want, StringComparison.Ordinal))];
    }

    private async Task<(RepoActivity? Repo, string? Problem)> OneAsync(Permit permit, string folder, DateTimeOffset since, CancellationToken ct)
    {
        var name = NameOf(folder);
        // A filter turns a file into what Git keeps, with a program the repository's own settings can name.
        var named = await Git(permit, folder, ct, "config", "-z", "--show-scope", "--name-only", "--get-regexp", @"^filter\.");
        var set = named is { ExitCode: 0 } ? named.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
        var off = new List<string>();
        for (int i = 0; i + 1 < set.Length; i += 2)
        {
            if (set[i] is not ("local" or "worktree")) continue;
            if (set[i + 1].Contains('=', StringComparison.Ordinal)) return (null, $"The settings of {name} aren't safe to use.");
            off.AddRange(["-c", set[i + 1] + (set[i + 1].EndsWith(".required", StringComparison.OrdinalIgnoreCase) ? "=false" : "=")]);
        }
        if (named is { TimedOut: true } or { ExitCode: > 1 }) return (null, $"Git couldn't read {name}.");

        var status = await Git(permit, folder, ct, [.. off, "status", "--porcelain=v2", "--branch", "-z", "--untracked-files=normal", "--ignore-submodules=all"]);
        if (status is null) return (null, "Git isn't installed.");
        if (status.TimedOut) return (null, $"Git took too long in {name}.");
        if (status.ExitCode != 0) return (null, $"Git couldn't read {name}.");
        string? branch = null;
        int ahead = 0, behind = 0;
        var files = new List<string>();
        var parts = status.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            var line = parts[i];
            if (line.StartsWith("# branch.head ", StringComparison.Ordinal)) branch = line[14..] is "(detached)" ? null : Line(line[14..], 100);
            else if (Regex.Match(line, @"^# branch\.ab \+(\d+) -(\d+)$") is { Success: true } ab) (ahead, behind) = (int.Parse(ab.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(ab.Groups[2].Value, CultureInfo.InvariantCulture));
            else if (line[0] == '#') continue;
            else
            {
                // The name comes after 1 space for new files, 8 for changed ones, 9 for renamed and 10 for conflicts.
                int spaces = line[0] switch { '?' => 1, '1' => 8, '2' => 9, 'u' => 10, _ => 0 };
                if (spaces > 0 && line.Split(' ', spaces + 1) is { } f && f.Length == spaces + 1) files.Add(Line(f[^1], 200));
                if (line[0] == '2') i++; // the old name
            }
        }

        var who = await Git(permit, folder, ct, "config", "user.email");
        var mail = who is { ExitCode: 0 } ? who.Output.Trim() : "";
        string[] mine = mail.Length > 0 ? ["--fixed-strings", $"--author=<{mail}>"] : [];
        var log = await Git(permit, folder, ct, ["log", "--branches", "--no-merges", "--no-ext-diff", "--no-textconv", "--no-show-signature", "--no-color", $"--max-count={MostCommits}",
            $"--since={since.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}", "-z", "--format=%h%x1f%cI%x1f%s", .. mine]);
        var commits = new List<Commit>();
        if (log is { ExitCode: 0 })
            foreach (var entry in log.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                if (entry.Split('\x1f') is [var id, var at, var subject] && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                    commits.Add(new(id.Trim(), when, Line(subject, 160)));
        return (new RepoActivity(name, branch, ahead, behind, [.. files.Take(MostFiles)], files.Count, commits), log is { TimedOut: true } ? $"Git took too long to list the commits in {name}." : null);
    }

    /// <summary>"owner/name" when the folder's origin is on GitHub.</summary>
    public async Task<string?> GitHubNameAsync(Permit permit, string folder, CancellationToken ct)
    {
        var origin = await Git(permit, folder, ct, "config", "--get", "remote.origin.url");
        return origin is { ExitCode: 0 } && Regex.Match(origin.Output.Trim(), @"^(?:https://(?:[^@/]+@)?github\.com/|git@github\.com:|ssh://git@github\.com/)(?<n>[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9._-]+?)(?:\.git)?/?$") is { Success: true } m
            ? m.Groups["n"].Value : null;
    }

    internal static string Line(string s, int max)
    {
        s = string.Join(' ', new string([.. s.Select(c => char.IsControl(c) ? ' ' : c)]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length > max ? s[..(max - 1)] + "…" : s;
    }
}

/// <summary>Failed workflow runs and pull requests, through the owner's own signed-in gh. Only a few fixed calls, and all of them only read.</summary>
public sealed class GitHubSource(ICommandRunner run, GitSource git)
{
    public const string Missing = "GitHub's program gh isn't installed, so GitHub wasn't checked.";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);
    private static readonly Dictionary<string, string?> Environment = new()
    { ["GH_PROMPT_DISABLED"] = "1", ["GH_NO_UPDATE_NOTIFIER"] = "1", ["NO_COLOR"] = "1", ["GH_PAGER"] = "cat", ["GH_DEBUG"] = null, ["GH_HOST"] = null, ["GH_REPO"] = null };

    private Task<CommandOutput?> Gh(Permit permit, CancellationToken ct, params string[] arguments) => run.GitHubAsync(permit.Again(), arguments, Environment, Patience, ct);

    /// <param name="sending">Called before GitHub gets to know which projects it's about.</param>
    public async Task<Fact<GitHubStatus>> StatusAsync(Permit permit, IReadOnlyList<string> folders, string project, CancellationToken ct, Action? sending = null)
    {
        var user = await Gh(permit, ct, "api", "user", "--jq", ".login");
        if (user is null) return Fact<GitHubStatus>.NotChecked(Missing);
        if (user.TimedOut) return Fact<GitHubStatus>.NotChecked("GitHub didn't answer.");
        if (user.ExitCode != 0)
            return Fact<GitHubStatus>.NotChecked(user.ExitCode == 4 || user.Errors.Contains("auth login", StringComparison.OrdinalIgnoreCase) || user.Errors.Contains("401", StringComparison.Ordinal)
                ? "gh isn't signed in to GitHub, so GitHub wasn't checked. Run gh auth login in a terminal." : "GitHub couldn't be reached.");

        var chosen = GitSource.Choose(folders, project).Take(GitSource.MostRepos);
        var names = (await Task.WhenAll(chosen.Select(f => git.GitHubNameAsync(permit, f, ct)))).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count > 0) sending?.Invoke();
        var problems = new List<string>();
        var runs = new List<WorkflowRun>();
        var pulls = new List<PullRequest>();
        var repos = await Task.WhenAll(names.Select(async n => (Name: n,
            Runs: await Gh(permit, ct, "run", "list", "--repo", n, "--limit", "30", "--json", "workflowName,headBranch,status,conclusion,createdAt,url"),
            Pulls: await Gh(permit, ct, "pr", "list", "--repo", n, "--state", "open", "--limit", "20", "--json", "number,title,url,author"))));
        foreach (var (name, r, p) in repos)
        {
            var project1 = name[(name.IndexOf('/') + 1)..];
            if (!Read(r, o => runs.Add(new(project1, Text(o, "workflowName"), Text(o, "headBranch"), Text(o, "status") == "completed" ? Text(o, "conclusion") : Text(o, "status"), When(o), Link(o))))
                | !Read(p, o => pulls.Add(Pull(o, project1)))) problems.Add($"GitHub couldn't tell everything about {project1}.");
        }
        // Only what's still broken: the newest run of each workflow on each branch.
        var last = runs.GroupBy(r => (r.Project, r.Workflow, r.Branch)).Select(g => g.MaxBy(r => r.At)!).OrderByDescending(r => r.At).ToList();
        var failed = last.Where(r => r.Result is "failure" or "timed_out" or "startup_failure").ToList();

        var reviews = new List<PullRequest>();
        if (project.Length == 0 && !Read(await Gh(permit, ct, "search", "prs", "--review-requested=@me", "--state=open", "--limit", "20", "--json", "number,title,url,author,repository"),
            o => reviews.Add(Pull(o, o.TryGetProperty("repository", out var repo) ? Text(repo, "name") : ""))))
            problems.Add("GitHub couldn't tell which reviews are waiting.");

        var status = new GitHubStatus([.. failed.Take(10)], [.. last.Take(project.Length > 0 ? 5 : 0)], [.. pulls.Take(20)], reviews);
        bool any = failed.Count + status.LastRuns.Count + pulls.Count + reviews.Count > 0;
        return new(any ? FactStatus.Found : problems.Count > 0 ? FactStatus.CouldNotCheck : FactStatus.NothingFound, status, problems.Count > 0 ? string.Join(" ", problems) : null);
    }

    private static PullRequest Pull(JsonElement o, string project) =>
        new(project, o.GetProperty("number").GetInt32(), Text(o, "title"), Link(o), o.TryGetProperty("author", out var a) ? Text(a, "login") : null);
    private static string Text(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? GitSource.Line(v.GetString()!, 160) : "";
    private static string Link(JsonElement o) => Text(o, "url") is var u && u.StartsWith("https://github.com/", StringComparison.Ordinal) ? u : "";
    private static DateTimeOffset When(JsonElement o) => DateTimeOffset.TryParse(Text(o, "createdAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : default;

    private static bool Read(CommandOutput? output, Action<JsonElement> each)
    {
        if (output is not { ExitCode: 0, TimedOut: false }) return false;
        try
        {
            using var doc = JsonDocument.Parse(output.Output);
            foreach (var o in doc.RootElement.EnumerateArray()) each(o);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { return false; }
    }
}

/// <summary>
/// The owner's calendar, from a private link. The link opens the calendar to anyone who has it, so it's in no message, log
/// or result: faults say only what kind they are.
/// </summary>
/// <param name="get">Gets the text at an address. Its faults are never passed on.</param>
public sealed class CalendarSource(Func<Permit, Uri, CancellationToken, Task<string>> get)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    private (Uri Link, DateTimeOffset At, string Text)? _last; // in memory only

    /// <summary>The address in a link as calendars give it, or null when it isn't one. Never one without encryption.</summary>
    public static Uri? Clean(string? link)
    {
        link = link?.Trim() ?? "";
        if (link.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) link = "https://" + link[9..];
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host.Contains('.') && uri.UserInfo.Length == 0 ? uri : null;
    }

    public async Task<Fact<CalendarDay>> DayAsync(Permit permit, string? link, DateOnly day, DateTimeOffset now, TimeZoneInfo here, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(link)) return Fact<CalendarDay>.Off("No calendar link is set up in Settings.");
        if (Clean(link) is not { } address) return Fact<CalendarDay>.NotChecked("The calendar link in Settings isn't one I can use.");
        string text;
        if (_last is { } last && last.Link == address && now - last.At < Fresh && now >= last.At) text = last.Text;
        else
        {
            try { text = await get(permit, address, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is not InputRefusedException) { return Fact<CalendarDay>.NotChecked("Your calendar couldn't be reached."); }
        }
        try
        {
            var from = Midnight(day);
            var found = CalendarFile.Between(text, from, Midnight(day.AddDays(1)), here);
            _last = (address, now, text);
            string Time(DateTimeOffset t) => t.ToString("h:mm tt", CultureInfo.InvariantCulture);
            var items = found.Entries.Select(e => new CalendarItem(e.Title, e.AllDay ? "all day" : e.Start < from ? $"until {Time(e.End)}" : e.End == e.Start ? Time(e.Start) : $"{Time(e.Start)} to {Time(e.End)}",
                e.Start, e.End, e.AllDay, e.Location.Length > 0 ? e.Location : null)).ToList();
            return new(items.Count > 0 ? FactStatus.Found : found.NotRead > 0 ? FactStatus.CouldNotCheck : FactStatus.NothingFound, new CalendarDay(day, items, found.NotRead),
                found.NotRead > 0 ? $"{found.NotRead} {(found.NotRead == 1 ? "event" : "events")} in your calendar couldn't be read." : null);
        }
        catch (FormatException) { return Fact<CalendarDay>.NotChecked("What the calendar link gives isn't a calendar."); }

        DateTimeOffset Midnight(DateOnly d)
        {
            var at = d.ToDateTime(default);
            while (here.IsInvalidTime(at)) at = at.AddMinutes(30); // some places change their clocks at midnight
            return new DateTimeOffset(at, here.GetUtcOffset(at));
        }
    }
}
