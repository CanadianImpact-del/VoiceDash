using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>A line under Status. The note shows when you point at it.</summary>
public sealed record Readout(string Label, string Note, string Value);

/// <summary>The lines under Status: which models and voices VoiceDash uses, and how much.</summary>
internal sealed class Readouts(AppSettings settings, Models models, ILocalServer local, ITranscriber whisper, AppList apps, TokenCounter tokens)
{
    private static PolicyRules Rules => Policies.Current;

    public IReadOnlyList<Readout> Now()
    {
        _ = tokens.ScanAsync();
        return
        [
            new("Claude", models.ClaudeReady ? "Connected" : "Offline", ClaudeText),
            new("Local model", LocalNote, local.State.ToString()),
            new("Hearing", "Speech recognition", !whisper.Ready ? "Loading" : whisper.AccurateReady ? (whisper.OnGpu ? "Whisper · GPU" : "Whisper · CPU") : "Whisper · fast"),
            new("Voice", "For spoken replies", VoiceText),
            new("Wake word", Rules.WakeWord ? "Listening" : "Hotkey only", Rules.WakeWord ? Wording.Capitalize(settings.WakeWord) : "Off"),
            new("Apps running", "Of those on the dashboard", $"{apps.Running} of {apps.All.Count}"),
            new("VoiceDash on for", "Since it started", OnFor),
            new("Tokens today", $"{TokenText.Short(tokens.Own.AllTime)} in all", TokenText.Short(tokens.Own.Today)),
            new("All Claude tokens today", tokens.AllSessions is { } all ? $"{TokenText.Short(all.AllTime)} in all" : "Counting…", tokens.AllSessions is { } a ? TokenText.Short(a.Today) : "—"),
        ];
    }

    private string ClaudeText => !Rules.Claude ? "Off" : !models.ClaudeConfigured ? "Not set up" : models.ViaClaudeCode ? "Claude · Code" : "Claude · API";

    private string LocalNote => local.State switch
    {
        LocalModelState.Off => Rules.LocalModel ? "Loads when needed" : "Turned off",
        LocalModelState.Loading => "Claude answers meanwhile",
        LocalModelState.Ready => "Answers first",
        _ => "Check Settings",
    };

    private string VoiceText => !settings.SpeakReplies ? "Muted" : settings.Voice is { } v ? (v.IndexOf(" (") is > 0 and var cut ? v[..cut] : v) : "Default";

    private static string OnFor
    {
        get
        {
            var up = DateTime.Now - Process.GetCurrentProcess().StartTime;
            return up.TotalDays >= 1 ? $"{(int)up.TotalDays}d {up.Hours}h" : up.TotalHours >= 1 ? $"{(int)up.TotalHours}h {up.Minutes}m" : $"{up.Minutes}m";
        }
    }
}
