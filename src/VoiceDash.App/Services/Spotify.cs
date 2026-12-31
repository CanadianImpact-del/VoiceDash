using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Plays, pauses and skips in the Spotify app by pressing the buttons in its window, the way a screen reader would.
/// Spotify's own remote-control service only works with Premium; this works on the free plan and needs no sign-in.
/// Button names are Spotify's English ones. These calls wait for Spotify, so run them off the UI thread.
/// </summary>
public static class Spotify
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30), PageTimeout = TimeSpan.FromSeconds(10), PressTimeout = TimeSpan.FromSeconds(5);
    private const string App = "spotify:", NotOpen = "Spotify isn't open.";
    private const string NoControls = "I can't find Spotify's play controls. Make sure Spotify is signed in, then try again.";

    /// <param name="action">"play", "pause", "next", "previous" or "playlist".</param>
    /// <param name="playlist">For "playlist": its name, or null for the last one played.</param>
    public static (bool Ok, string Message) Do(Permit permit, string action, string? playlist)
    {
        Policies.Check(permit, PolicyAction.Media, app: App);
        try
        {
            bool mayOpen = action is "play" or "playlist";
            if (Window() == IntPtr.Zero)
            {
                if (!mayOpen) return (false, NotOpen);
                Processes.Start(permit.Also(PolicyAction.Launch, app: App), new ProcessStartInfo(App) { UseShellExecute = true });
            }
            if (WaitFor(PlayerButtons, StartTimeout) is null) return (false, NoControls);

            return action switch
            {
                "playlist" => PlayPlaylist(permit, playlist),
                "play" => PressPlayer(permit, "Play", "Pause") switch
                {
                    Pressed.Yes => (true, "Playing Spotify."),
                    Pressed.Already => (true, "Spotify is already playing."),
                    _ => (false, "Spotify didn't start playing. Try picking a playlist, like “play my latest playlist”."),
                },
                "pause" => PressPlayer(permit, "Pause", "Play") switch
                {
                    Pressed.Yes => (true, "Paused."),
                    Pressed.Already => (true, "Spotify is already paused."),
                    _ => (false, "I couldn't pause Spotify."),
                },
                "next" => PressPlayer(permit, "Next", null) == Pressed.Yes ? (true, "Next song.") : (false, CantSkip("skip")),
                "previous" => PressPlayer(permit, "Previous", null) == Pressed.Yes ? (true, "Going back.") : (false, CantSkip("go back")),
                _ => (false, $"I don't know how to {action} in Spotify."),
            };
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Starting Spotify", ex);
            return (false, "I couldn't open Spotify. It may not be installed.");
        }
        catch (Exception ex) when (IsGone(ex))
        {
            AppPaths.LogError("Controlling Spotify", ex);
            return (false, "Spotify stopped responding to me. Try again.");
        }
    }

    private static (bool Ok, string Message) PlayPlaylist(Permit permit, string? name)
    {
        // The library fills in a moment after the rest of the window.
        var rows = WaitFor(() => LibraryRows() is { Count: > 0 } r ? r : null, PageTimeout);
        if (rows is null) return (false, "I can't see your library in Spotify. Make sure Spotify is signed in, then try again.");
        if (SpotifyLibrary.Pick(rows.Select(r => r.Name).ToList(), name) is not { } pick)
            return (false, name is null ? "I don't see any playlists in your Spotify library." : $"I don't see a playlist called {name} in your Spotify library.");

        if (!Invoke(permit, rows[pick.Row].Element)) return (false, $"I couldn't open {pick.Title} in Spotify.");

        // The playlist's page has a button named after it: "Play Discover Weekly", or "Pause …" while it's playing.
        string play = "Play " + pick.Title, pause = "Pause " + pick.Title;
        var button = WaitFor(() => Button(play) ?? Button(pause), PageTimeout);
        if (button is null) return (false, $"I opened {pick.Title}, but I can't find its play button.");
        if (button.Current.Name == pause) return (true, $"{pick.Title} is already playing.");
        if (!Invoke(permit, button)) return (false, $"I opened {pick.Title}, but couldn't press play.");
        // On the free plan an ad finishes first; the playlist's button only changes once its music starts.
        var started = WaitFor(() => Button(pause) is not null ? "music" : AdPlaying() ? "ad" : null, PressTimeout);
        return started == "ad" ? (true, $"{pick.Title} comes on after this ad.")
            : started is not null ? (true, $"Playing {pick.Title}.")
            : (false, $"I pressed play on {pick.Title}, but Spotify didn't start it.");
    }

    private enum Pressed { Yes, Already, No }

    /// <summary>Presses a player button. With an opposite (Play and Pause), waits until Spotify shows it, so success is real.</summary>
    private static Pressed PressPlayer(Permit permit, string name, string? opposite)
    {
        var buttons = PlayerButtons() ?? [];
        if (buttons.FirstOrDefault(b => b.Name == name) is not { Element: not null } button)
            return opposite is not null && buttons.Any(b => b.Name == opposite) ? Pressed.Already : Pressed.No;
        if (!button.Element.Current.IsEnabled || !Invoke(permit, button.Element)) return Pressed.No;
        if (opposite is null) return Pressed.Yes;
        return WaitFor(() => PlayerButtons()?.Any(b => b.Name == opposite) == true ? "" : null, PressTimeout) is not null ? Pressed.Yes : Pressed.No;
    }

    private static string CantSkip(string what) =>
        AdPlaying() ? $"An ad is playing, so Spotify won't let me {what} until it's over." : $"Spotify won't let me {what} right now.";

    private static bool AdPlaying() =>
        Root()?.FindFirst(TreeScope.Descendants, Is(ControlType.Group, "Now playing bar"))
            ?.FindFirst(TreeScope.Descendants, Is(ControlType.Group, "Advertisement")) is not null;

    private readonly record struct Named(string Name, AutomationElement Element);

    private static IntPtr Window()
    {
        var hwnd = IntPtr.Zero;
        foreach (var p in Process.GetProcessesByName("Spotify"))
            using (p)
            {
                try { if (hwnd == IntPtr.Zero) hwnd = p.MainWindowHandle; }
                catch (InvalidOperationException) { } // exited meanwhile
            }
        return hwnd;
    }

    private static AutomationElement? Root() => Window() is var hwnd && hwnd != IntPtr.Zero ? AutomationElement.FromHandle(hwnd) : null;

    private static Condition Is(ControlType type, string? name = null)
    {
        var ofType = new PropertyCondition(AutomationElement.ControlTypeProperty, type);
        return name is null ? ofType : new AndCondition(ofType, new PropertyCondition(AutomationElement.NameProperty, name));
    }

    private static AutomationElement? Button(string name) => Root()?.FindFirst(TreeScope.Descendants, Is(ControlType.Button, name));

    private static List<Named>? ButtonsIn(ControlType type, string name) =>
        Root()?.FindFirst(TreeScope.Descendants, Is(type, name))?.FindAll(TreeScope.Descendants, Is(ControlType.Button))
            .Cast<AutomationElement>().Select(b => new Named(b.Current.Name, b)).ToList();

    /// <summary>Previous, Play or Pause, Next... Null until Spotify has loaded.</summary>
    private static List<Named>? PlayerButtons() => ButtonsIn(ControlType.Group, "Player controls") is { Count: > 0 } b ? b : null;

    private static List<Named>? LibraryRows() => ButtonsIn(ControlType.DataGrid, "Your Library");

    private static bool Invoke(Permit permit, AutomationElement element)
    {
        if (!element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)) return false;
        permit.StillWanted(); // until its window and its page were there, half a minute may have gone by
        ((InvokePattern)pattern).Invoke();
        return true;
    }

    // Spotify redraws its page constantly, so elements can vanish while they're being read.
    private static bool IsGone(Exception ex) =>
        ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException;

    private static T? WaitFor<T>(Func<T?> find, TimeSpan timeout) where T : class
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try { if (find() is { } found) return found; }
            catch (Exception ex) when (IsGone(ex)) { }
            if (clock.Elapsed > timeout) return null;
            Thread.Sleep(250);
        }
    }
}
