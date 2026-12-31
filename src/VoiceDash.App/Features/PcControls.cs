using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>What the PC itself has buttons for: sound, brightness, players, the battery and the lock.</summary>
internal sealed class PcControls(IWindowsControls pc, IDesktop desktop, WindowWork windows, StopSwitch stop, Speaking speaking) : ICommandHandler, IToolHandler
{
    public IReadOnlyList<CommandKind> Kinds { get; } =
        [CommandKind.Volume, CommandKind.Brightness, CommandKind.Media, CommandKind.Spotify, CommandKind.Battery, CommandKind.LockPc];

    public IReadOnlyList<string> Tools { get; } = ["volume", "brightness", "media", "spotify", "battery", "lock_pc"];

    public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling)
    {
        var permit = ruling.Permit;
        switch (command.Kind)
        {
            case CommandKind.Volume: speaking.Reply(ChangeVolume(permit, command.Target!, command.Text).Message); break;
            case CommandKind.Brightness: speaking.Reply(ChangeBrightness(permit, command.Target!, command.Text).Message); break;
            case CommandKind.Media: stop.Unwaited(stop.TellAsync(PlayerAsync(permit, command.Target!))); break;
            case CommandKind.Spotify: return SpotifyOrPlayerAsync(permit, command, phrase.Text);
            case CommandKind.Battery: speaking.Reply(Battery()); break;
            case CommandKind.LockPc: Lock(permit); break;
            default: throw new NotSupportedException($"{command.Kind}");
        }
        return Task.FromResult(true);
    }

    public Task<ToolOutcome> RunAsync(ToolRequest request, Ruling ruling)
    {
        var ((tool, target, _), permit) = (request.Action, ruling.Permit);
        var action = int.TryParse(target, out var _) ? "set" : target;
        return Task.FromResult(tool switch
        {
            "volume" => ChangeVolume(permit, action, target).ForModel(),
            "brightness" => ChangeBrightness(permit, action, target).ForModel(),
            "media" => Telling(() => stop.Unwaited(stop.TellAsync(PlayerAsync(permit, target)))),
            "spotify" => StartSpotify(permit, target),
            "battery" => Telling(() => speaking.Reply(Battery())),
            "lock_pc" => Telling(() => Lock(permit)),
            _ => throw new NotSupportedException(tool),
        });

        static ToolOutcome Telling(Action act) { act(); return new ToolOutcome("VoiceDash did that and is telling the user.", Spoken: ""); }
    }

    private (bool Ok, string Message) ChangeVolume(Permit permit, string action, string? percent)
    {
        if (pc.Volume() is not var (now, muted)) return (false, "I don't see a speaker to control.");
        switch (action)
        {
            case "level": return (true, muted ? $"The sound is muted, at {now} percent." : $"The volume is at {now} percent.");
            case "mute": return (pc.Mute(permit, true), "Muted.");
            case "unmute": return (pc.Mute(permit, false), "The sound is back on.");
        }
        int to = action switch { "up" => Math.Min(100, now + 10), "down" => Math.Max(0, now - 10), _ => int.Parse(percent!) };
        return pc.SetVolume(permit, to) ? (true, $"Volume at {to} percent.") : (false, "I couldn't change the volume.");
    }

    private (bool Ok, string Message) ChangeBrightness(Permit permit, string action, string? percent)
    {
        if (pc.Brightness() is not { } now) return (false, "This screen doesn't let me change its brightness.");
        int to = action switch { "up" => Math.Min(100, now + 15), "down" => Math.Max(5, now - 15), _ => int.Parse(percent!) };
        return pc.SetBrightness(permit, to) ? (true, $"Brightness at {to} percent.") : (false, "This screen doesn't let me change its brightness.");
    }

    public string Battery() => pc.Battery() switch
    {
        null => "This PC doesn't have a battery that I can see.",
        { Percent: 100, PluggedIn: true } => "The battery is full and it's plugged in.",
        { PluggedIn: true } b => $"The battery is at {b.Percent} percent and it's plugged in.",
        { MinutesLeft: { } m } b => $"The battery is at {b.Percent} percent, with about {SpokenTime.Say(TimeSpan.FromMinutes(Math.Max(1, m)))} left.",
        var b => $"The battery is at {b.Percent} percent.",
    };

    private void Lock(Permit permit)
    {
        speaking.Reply("Locking the PC.");
        if (!pc.Lock(permit)) speaking.Reply("Windows didn't let me lock it.");
    }

    // ---------- players ----------

    /// <summary>Whatever is playing, in any app.</summary>
    private async Task<string> PlayerAsync(Permit permit, string action)
    {
        try
        {
            return await pc.MediaAsync(permit, action) switch
            {
                null => "Nothing is playing that I can control.",
                { Ok: false } => "That player didn't do it.",
                _ => action switch { "play" => "Playing.", "pause" => "Paused.", "next" => "Skipped to the next one.", _ => "Back to the one before." },
            };
        }
        catch (Exception ex) when (ex is not InputRefusedException) { AppPaths.LogError("Controlling a player", ex); return "That player didn't do it."; }
    }

    /// <summary>"pause", "next song": Spotify's, unless Spotify wasn't named and something else is what's playing.</summary>
    private async Task<bool> SpotifyOrPlayerAsync(Permit permit, VoiceCommand command, string said)
    {
        var pressed = stop.Token;
        bool elsewhere = false;
        if (command.Target is not ("playlist" or "play") && !said.Contains("spotify", StringComparison.OrdinalIgnoreCase))
            try { elsewhere = await pc.PlayingElsewhereAsync(); }
            catch (Exception ex) { AppPaths.LogError("Looking for a player", ex); }
        if (pressed.IsCancellationRequested) return true;
        if (!elsewhere) return await windows.SayAsync(() => desktop.Spotify(permit, command.Target!, command.Text));
        await stop.TellAsync(PlayerAsync(permit, command.Target!));
        return true;
    }

    /// <summary>Opening Spotify can take a while, so nobody waits for it, and it says the result itself.</summary>
    private ToolOutcome StartSpotify(Permit permit, string target)
    {
        var (action, playlist) = SpotifyLibrary.FromTag(target);
        _ = windows.SayAsync(() => desktop.Spotify(permit, action, playlist));
        return new ToolOutcome("VoiceDash is doing that in Spotify and will say how it went.", Spoken: "");
    }
}
