namespace VoiceDash.Core.Tests;

/// <summary>Who asks, for tests: somebody on a PC with nothing special set, unless a test says otherwise.</summary>
internal static class Asking
{
    public static readonly PolicyRules Developer = PolicyRules.From(new UserChoices()), Restricted = PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted });

    public static Asker By(CommandSource source, PolicyRules? rules = null, bool followUp = false, bool unattended = false, bool untrusted = false, CancellationToken stop = default) =>
        new(source, rules ?? Developer, followUp, unattended, untrusted, stop);

    private static readonly DateTimeOffset T0 = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The owner saw the card for it, and clicked Approve.</summary>
    public static Approval Clicked(PolicyAction action)
    {
        var gate = new InputGate();
        var ticket = gate.Begin(action, T0)!;
        Assert.Equal(ApprovalOutcome.Approved, gate.Click(ticket, approve: true, T0.AddSeconds(2)));
        return ticket.Yes!;
    }

    public static readonly WindowInfo Notepad = new(1, "notepad", "Notepad", "Untitled - Notepad"), ClaudeCode = new(2, "WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS", ActionPolicy.BuildWindowTitle);

    /// <summary>All that the rules want to know, so that they allow it once the owner has clicked.</summary>
    public static PolicyRequest For(PolicyAction action, Asker by) => new(action, by,
        action is PolicyAction.CodeApprove or PolicyAction.CodeReview ? ClaudeCode : Notepad, new FieldInfo(FieldKind.Text), Text: "x", Key: "tab");

    /// <summary>A permit from before the owner pressed Stop.</summary>
    public static Permit Stopped(PolicyAction action) => Ruling.On(For(action, By(CommandSource.Voice, stop: new CancellationToken(canceled: true))), Clicked(action)).Permit;

    /// <summary>The owner wants it, and has clicked if that's needed.</summary>
    public static Permit Allowed(PolicyAction action, PolicyRules? rules = null, CancellationToken stop = default) => Ruling.On(For(action, By(CommandSource.Voice, rules, stop: stop)), Clicked(action)).Permit;

    /// <summary>The same for a step that said it needs a click.</summary>
    public static ApprovedStep Clicked(StepResult step) => new(step.Window!, Clicked(step.Action));

    /// <summary>The owner was asked whether to close an app, and said yes.</summary>
    public static Approval SaidYes()
    {
        var gate = new ConfirmationGate();
        gate.Request(new VoiceCommand(CommandKind.Close, "Notepad"), T0);
        return gate.Resolve(new VoiceCommand(CommandKind.Confirm), T0.AddSeconds(2)).Yes!;
    }
}

/// <summary>An organization with the Restricted profile and a list of the commands there are.</summary>
internal sealed class Listed(params string[] commands) : IPolicySource
{
    public object? Value(string name) => name == "Profile" ? "Restricted" : null;
    public IReadOnlyList<object?>? List(string name) => name == "ApprovedCommands" ? commands : null;
}

/// <summary>What needs a permit, for tests that are about something else: the owner wants it, and the rules are the usual ones.</summary>
internal static class WithPermit
{
    private static Permit For(PolicyAction action) => Asking.Allowed(action);

    public static MemoryNote Save(this MemoryFolder folder, string text, NoteSource source, string from, DateTimeOffset now) => folder.Save(For(PolicyAction.ChangeMemory), Asking.Developer, text, source, from, now);
    public static void Apply(this MemoryFolder folder, WikiChange change) => folder.Apply(For(PolicyAction.ChangeMemory), Asking.Developer, change);
    public static IReadOnlyList<string> Forget(this MemoryFolder folder, ForgetPlan plan) => folder.Forget(For(PolicyAction.ChangeMemory), Asking.Developer, plan);
    public static string Save(this Website page, string folder) => page.Save(For(PolicyAction.MakeWebsite), Asking.Developer, folder);

    public static Task<FetchedPage> ReadAsync(this PageFetcher pages, Uri address, string[] blocked, CancellationToken ct) =>
        pages.ReadAsync(For(PolicyAction.ReadPage), address, PolicyRules.From(new UserChoices { BlockedSites = blocked }), ct);
    public static Task<string> HtmlAsync(this PageFetcher pages, Uri address, CancellationToken ct) => pages.HtmlAsync(For(PolicyAction.OpenWebsite), address, Asking.Developer, ct);

    public static Task<Fact<IReadOnlyList<RepoActivity>>> ActivityAsync(this GitSource git, IReadOnlyList<string> folders, string project, DateTimeOffset since, CancellationToken ct) =>
        git.ActivityAsync(For(PolicyAction.ReadGit), folders, project, since, ct);
    public static Task<Fact<GitHubStatus>> StatusAsync(this GitHubSource gitHub, IReadOnlyList<string> folders, string project, CancellationToken ct) => gitHub.StatusAsync(For(PolicyAction.ReadGitHub), folders, project, ct);
    public static Task<Fact<CalendarDay>> DayAsync(this CalendarSource calendar, string? link, DateOnly day, DateTimeOffset now, TimeZoneInfo here, CancellationToken ct) =>
        calendar.DayAsync(For(PolicyAction.ReadCalendar), link, day, now, here, ct);
}
