using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>Opening and closing apps, and what their windows look like.</summary>
/// <param name="openSite">For a name that isn't an app's.</param>
internal sealed class Apps(IAnswering answering, AppList list, IPrograms programs, IDesktop desktop, Func<Permit, string, (bool Ok, string Message)> openSite,
    WindowWork windows, LastRequest lastRequest, Questions questions, Speaking speaking) : IFeature
{
    private string? _lastOpened; // what "it" means in "bring it to the front"

    public IReadOnlyList<Ability> Abilities =>
    [
        new("launch_app", (c, phrase, r) => LaunchAsync(r.Permit, c.Target!, phrase), (a, r) => LaunchForModel(r.Permit, a.Target)) { Means = AppOrWebsite },
        new("close_app", (c, _, r) => AskToClose(r, c.Target!), (a, r) => CloseForModel(r, a.Target)),
        new("focus_app", (c, phrase, r) => FocusAsync(r.Permit, c.Target, phrase),
            (a, r) => InWindowAsync(() => desktop.Find(a.Target) is { } open ? desktop.BringToFront(r.Permit, open) : (false, $"{a.Target} isn't open."))),
        new(CommandKind.WindowSize, (c, _, r) => windows.SayAsync(() => Resize(r.Permit, c.Target!, c.Text))),
        .. new[] { "fullscreen", "exit_fullscreen", "maximize", "minimize" }.Select(size =>
            new Ability(size, (a, r) => InWindowAsync(() => Resize(r.Permit, size.Replace('_', ' '), a.Target.Length == 0 ? null : a.Target)))),
        new("store_search", (c, _, r) => speaking.Reply(SearchStore(r.Permit, c.Target!).Message), (a, r) => SearchStore(r.Permit, a.Target).ForModel()),
    ];

    private async Task<ToolOutcome> InWindowAsync(Func<(bool Ok, string Message)> work) => (await windows.RunAsync(work)).ForModel();

    private (bool Ok, string Message) SearchStore(Permit permit, string words)
    {
        var result = desktop.StoreSearch(permit, words);
        if (result.Ok) lastRequest.Sent("what you asked for", "the Microsoft Store");
        return result;
    }

    // ---------- opening ----------

    /// <summary>"Open youtube" is about a website, unless there's an app that goes by that name.</summary>
    private VoiceCommand AppOrWebsite(VoiceCommand command) =>
        WebSites.IsKnown(command.Target!) && list.Match(command.Target!).Status == MatchStatus.NotFound && programs.FindInstalled(command.Target!) is null
            ? command with { Kind = CommandKind.OpenWebsite } : command;

    private Task<bool> LaunchAsync(Permit permit, string target, Phrase phrase)
    {
        var match = list.Match(target);
        if (match.Status == MatchStatus.Ambiguous) speaking.Reply(WhichOne(match));
        // Not on the dashboard, but installed: anything in the Start menu.
        else if ((match.App ?? programs.FindInstalled(target)) is { } app) speaking.Reply(Launch(permit, app).Message);
        // "bring youtube to the front": not an app, but a well-known website.
        else if (WebSites.IsKnown(target)) return windows.SayAsync(() => openSite(permit.Also(PolicyAction.OpenWebsite), target));
        // "open whatever I use for music" isn't an app name; Claude may know what was meant.
        else answering.Unknown(target, phrase.Text);
        return Task.FromResult(true);
    }

    private ToolOutcome LaunchForModel(Permit permit, string name)
    {
        var match = list.Match(name);
        if (match.Status == MatchStatus.Ambiguous) return SeveralMatch(match);
        if ((match.App ?? programs.FindInstalled(name)) is not { } app) return new ToolOutcome($"I couldn't find an app called {name} on this PC.", IsError: true);
        return Launch(permit, app) is { Ok: false } failed ? failed.ForModel() : new ToolOutcome($"Opened {app.Name}.");
    }

    private (bool Ok, string Message) Launch(Permit permit, AppEntry app)
    {
        try
        {
            programs.Launch(permit, app);
            if (app.Path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) lastRequest.Sent("what you asked for", LastRequest.Browser); // the dashboard takes addresses too
            _lastOpened = app.Name;
            return (true, $"Opening {app.Name}.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            AppPaths.LogError($"Launching {app.Name}", ex);
            return (false, $"I couldn't open {app.Name}. It may have been moved or uninstalled.");
        }
    }

    private static string WhichOne(MatchResult match) => $"Did you mean {Wording.JoinOr(match.Candidates.Select(a => a.Name))}?";

    private static ToolOutcome SeveralMatch(MatchResult match) =>
        new($"Several apps match: {string.Join(", ", match.Candidates.Select(a => a.Name))}. Ask the user which one.", Spoken: WhichOne(match));

    // ---------- closing, which the owner always confirms ----------

    private void AskToClose(Ruling ruling, string target)
    {
        var match = list.Match(target);
        if (match.Status == MatchStatus.Ambiguous) speaking.Reply($"Which one: {Wording.JoinOr(match.Candidates.Select(a => a.Name))}?");
        else if (match.Status == MatchStatus.NotFound) speaking.Reply($"I couldn't find {target} on your dashboard.");
        else AskToClose(ruling, match.App!);
    }

    private ToolOutcome CloseForModel(Ruling ruling, string target)
    {
        var match = list.Match(target);
        if (match.Status == MatchStatus.Ambiguous) return SeveralMatch(match);
        if (match.Status == MatchStatus.NotFound) return new ToolOutcome($"I can only close apps on the dashboard, and {target} isn't one.", IsError: true);
        AskToClose(ruling, match.App!);
        return new ToolOutcome($"VoiceDash is now asking the user out loud whether to close {match.App!.Name}. Don't ask again or add more.", Spoken: "");
    }

    private void AskToClose(Ruling ruling, AppEntry app)
    {
        if (!programs.IsRunning(app) && programs.CanTellIfRunning(app))
        {
            speaking.Reply($"{app.Name} isn't running.");
            return;
        }
        // Now that it's known which app: there's no point in asking about one that may not be closed.
        if (ActionPolicy.Decide(ruling.Request with { App = PolicyRules.AppKey(app) }) is { Decision: PolicyDecision.Block } no) speaking.Reply(no.Reason);
        else questions.AskToClose(app, ruling);
    }

    /// <param name="permit">There since the owner said yes.</param>
    public void Close(Permit permit, AppEntry app)
    {
        speaking.Reply(programs.Close(permit, app) switch
        {
            CloseOutcome.Closed => $"Closing {app.Name}.",
            CloseOutcome.NotRunning => $"{app.Name} isn't running.",
            CloseOutcome.Refused => $"I won't close {app.Name}, because Windows needs it running.",
            _ => $"I can only close apps added as .exe files, and {app.Name} isn't one.",
        });
        list.RefreshRunning();
    }

    // ---------- windows ----------

    /// <summary>Brings an app's window forward; opens the app if it isn't running.</summary>
    private Task<bool> FocusAsync(Permit permit, string? target, Phrase phrase)
    {
        var name = target ?? _lastOpened;
        if (name is null) speaking.Reply("Which app should I bring to the front?");
        else if (desktop.Find(name) is { } window) return windows.SayAsync(() => desktop.BringToFront(permit, window));
        else if (target is null) speaking.Reply($"{name} isn't open anymore.");
        else return LaunchAsync(permit.Also(PolicyAction.Launch), name, phrase); // not running: "bring Blender to the front" opens it
        return Task.FromResult(true);
    }

    /// <summary>Fullscreen, maximize, minimize or restore: the named app's window, or the one in front.</summary>
    private (bool Ok, string Message) Resize(Permit permit, string action, string? app)
    {
        var window = app is null ? desktop.Top() : desktop.Find(app);
        if (window is null) return (false, app is null ? "I don't see a window to change." : $"I don't see {app} open.");
        return desktop.Size(permit, window, action);
    }
}
