using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>Opening and closing apps, and what their windows look like.</summary>
/// <param name="openSite">For "open youtube", which is no app. The second word is the browser, if one was named.</param>
internal sealed class Apps(IFeatureHost host, AppList list, IPrograms programs, IDesktop desktop, Func<string, string?, (bool Ok, string Message)> openSite,
    WindowWork windows, Questions questions, Speaking speaking) : ICommandHandler, IToolHandler
{
    private string? _lastOpened; // what "it" means in "bring it to the front"

    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.Launch, CommandKind.Close, CommandKind.FocusApp, CommandKind.WindowSize, CommandKind.StoreSearch];

    public IReadOnlyList<string> Tools { get; } = ["launch_app", "close_app", "focus_app", "fullscreen", "exit_fullscreen", "maximize", "minimize", "store_search"];

    public Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        switch (command.Kind)
        {
            case CommandKind.Launch: Launch(command.Target!, phrase.Text); break;
            case CommandKind.Close: AskToClose(command.Target!); break;
            case CommandKind.FocusApp: return FocusAsync(command.Target, phrase.Text);
            case CommandKind.WindowSize: return windows.SayAsync(() => Resize(command.Target!, command.Text));
            case CommandKind.StoreSearch: speaking.Reply(desktop.StoreSearch(command.Target!).Message); break;
            default: throw new NotSupportedException($"{command.Kind}");
        }
        return Task.FromResult(true);
    }

    public Task<ToolOutcome> RunAsync(ToolRequest request)
    {
        var (tool, target, _) = request.Action;
        var app = target.Length == 0 ? null : target;
        return Task.FromResult(tool switch
        {
            "launch_app" => LaunchForModel(target),
            "close_app" => CloseForModel(target),
            "focus_app" => (desktop.Find(target) is { } open ? desktop.BringToFront(open) : (false, $"{target} isn't open.")).ForModel(),
            "fullscreen" or "maximize" or "minimize" => Resize(tool, app).ForModel(),
            "exit_fullscreen" => Resize("exit fullscreen", app).ForModel(),
            "store_search" => desktop.StoreSearch(target).ForModel(),
            _ => throw new NotSupportedException(tool),
        });
    }

    // ---------- opening ----------

    private void Launch(string target, string said)
    {
        var match = list.Match(target);
        if (match.Status == MatchStatus.Ambiguous) speaking.Reply(WhichOne(match));
        // Not on the dashboard, but installed: anything in the Start menu.
        else if ((match.App ?? programs.FindInstalled(target)) is { } app) speaking.Reply(TryLaunch(app).Message);
        // "open youtube": not an app, but a well-known website.
        else if (WebSites.IsKnown(target)) speaking.Reply(openSite(target, null).Message);
        // "open whatever I use for music" isn't an app name; Claude may know what was meant.
        else host.Unknown(target, said);
    }

    private ToolOutcome LaunchForModel(string name)
    {
        var match = list.Match(name);
        if (match.Status == MatchStatus.Ambiguous) return SeveralMatch(match);
        if ((match.App ?? programs.FindInstalled(name)) is not { } app) return new ToolOutcome($"I couldn't find an app called {name} on this PC.", IsError: true);
        return TryLaunch(app) is { Ok: false } failed ? failed.ForModel() : new ToolOutcome($"Opened {app.Name}.");
    }

    private (bool Ok, string Message) TryLaunch(AppEntry app)
    {
        try
        {
            programs.Launch(app);
            _lastOpened = app.Name;
            return (true, $"Opening {app.Name}.");
        }
        catch (InputRefusedException ex) { return (false, ex.Message); }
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

    private void AskToClose(string target)
    {
        var match = list.Match(target);
        if (match.Status == MatchStatus.Ambiguous) speaking.Reply($"Which one: {Wording.JoinOr(match.Candidates.Select(a => a.Name))}?");
        else if (match.Status == MatchStatus.NotFound) speaking.Reply($"I couldn't find {target} on your dashboard.");
        else AskToClose(match.App!);
    }

    private ToolOutcome CloseForModel(string target)
    {
        var match = list.Match(target);
        if (match.Status == MatchStatus.Ambiguous) return SeveralMatch(match);
        if (match.Status == MatchStatus.NotFound) return new ToolOutcome($"I can only close apps on the dashboard, and {target} isn't one.", IsError: true);
        AskToClose(match.App!);
        return new ToolOutcome($"VoiceDash is now asking the user out loud whether to close {match.App!.Name}. Don't ask again or add more.", Spoken: "");
    }

    private void AskToClose(AppEntry app)
    {
        if (!programs.IsRunning(app) && programs.CanTellIfRunning(app))
        {
            speaking.Reply($"{app.Name} isn't running.");
            return;
        }
        if (ActionPolicy.Decide(new PolicyRequest(PolicyAction.CloseApp, host.By(CommandSource.Voice), App: PolicyRules.AppKey(app))) is { Decision: PolicyDecision.Block } no)
        {
            speaking.Reply(no.Reason);
            return;
        }
        questions.AskToClose(app);
    }

    /// <summary>The owner said yes.</summary>
    public void Close(AppEntry app)
    {
        speaking.Reply(programs.Close(app) switch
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
    private Task<bool> FocusAsync(string? target, string said)
    {
        var name = target ?? _lastOpened;
        if (name is null) speaking.Reply("Which app should I bring to the front?");
        else if (desktop.Find(name) is { } window) return windows.SayAsync(() => desktop.BringToFront(window));
        else if (target is null) speaking.Reply($"{name} isn't open anymore.");
        else Launch(name, said); // not running: "bring Blender to the front" opens it
        return Task.FromResult(true);
    }

    /// <summary>Fullscreen, maximize, minimize or restore: the named app's window, or the one in front.</summary>
    private (bool Ok, string Message) Resize(string action, string? app)
    {
        var window = app is null ? desktop.Top() : desktop.Find(app);
        if (window is null) return (false, app is null ? "I don't see a window to change." : $"I don't see {app} open.");
        return desktop.Size(window, action);
    }
}
