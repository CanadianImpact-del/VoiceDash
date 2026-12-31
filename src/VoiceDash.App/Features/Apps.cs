using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>Opening and closing apps, and what their windows look like.</summary>
/// <param name="openSite">For "open youtube", which is no app.</param>
internal sealed class Apps(IFeatureHost host, AppList list, IPrograms programs, IDesktop desktop, Func<Permit, string, (bool Ok, string Message)> openSite,
    WindowWork windows, Questions questions, Speaking speaking) : ICommandHandler, IToolHandler
{
    private string? _lastOpened; // what "it" means in "bring it to the front"

    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.Launch, CommandKind.Close, CommandKind.FocusApp, CommandKind.WindowSize, CommandKind.StoreSearch];

    public IReadOnlyList<string> Tools { get; } = ["launch_app", "close_app", "focus_app", "fullscreen", "exit_fullscreen", "maximize", "minimize", "store_search"];

    public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling)
    {
        switch (command.Kind)
        {
            case CommandKind.Launch: return LaunchAsync(ruling.Permit, command.Target!, phrase);
            case CommandKind.Close: AskToClose(ruling, command.Target!); break;
            case CommandKind.FocusApp: return FocusAsync(ruling.Permit, command.Target, phrase);
            case CommandKind.WindowSize: return windows.SayAsync(() => Resize(ruling.Permit, command.Target!, command.Text));
            case CommandKind.StoreSearch: speaking.Reply(desktop.StoreSearch(ruling.Permit, command.Target!).Message); break;
            default: throw new NotSupportedException($"{command.Kind}");
        }
        return Task.FromResult(true);
    }

    public async Task<ToolOutcome> RunAsync(ToolRequest request, Ruling ruling)
    {
        var (tool, target, _) = request.Action;
        var app = target.Length == 0 ? null : target;
        return tool switch
        {
            "launch_app" => LaunchForModel(ruling.Permit, target),
            "close_app" => CloseForModel(ruling, target),
            "focus_app" => await InWindow(() => desktop.Find(target) is { } open ? desktop.BringToFront(ruling.Permit, open) : (false, $"{target} isn't open.")),
            "fullscreen" or "maximize" or "minimize" => await InWindow(() => Resize(ruling.Permit, tool, app)),
            "exit_fullscreen" => await InWindow(() => Resize(ruling.Permit, "exit fullscreen", app)),
            "store_search" => desktop.StoreSearch(ruling.Permit, target).ForModel(),
            _ => throw new NotSupportedException(tool),
        };

        async Task<ToolOutcome> InWindow(Func<(bool Ok, string Message)> work) => (await windows.RunAsync(work)).ForModel();
    }

    // ---------- opening ----------

    private Task<bool> LaunchAsync(Permit permit, string target, Phrase phrase)
    {
        var match = list.Match(target);
        if (match.Status == MatchStatus.Ambiguous) speaking.Reply(WhichOne(match));
        // Not on the dashboard, but installed: anything in the Start menu.
        else if ((match.App ?? programs.FindInstalled(target)) is { } app) speaking.Reply(Launch(permit, app).Message);
        // "open youtube": not an app, but a well-known website.
        else if (WebSites.IsKnown(target)) return windows.SayAsync(() => openSite(permit.Also(PolicyAction.OpenWebsite), target));
        // "open whatever I use for music" isn't an app name; Claude may know what was meant.
        else host.Unknown(target, phrase.Text);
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
