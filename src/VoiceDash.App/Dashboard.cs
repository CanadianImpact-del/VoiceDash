using System.Windows.Media;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>
/// What the window says about VoiceDash: what the microphone is up to, what's running, what the last request was, and the owner's switches.
/// It listens to the parts that know, so that none of them has to know there's a window.
/// </summary>
internal sealed class Dashboard : Observable
{
    private readonly AppSettings _settings;
    private readonly Listening _listening;
    private readonly FollowUpWindow _followUp;
    private readonly Questions _questions;
    private readonly Thinking _thinking;
    private readonly Models _models;
    private readonly SkillRuns _skills;
    private readonly MorningBrief _brief;
    private readonly Func<bool> _makingWebsite;
    private readonly LastRequest _lastRequest;

    public Dashboard(AppSettings settings, Listening listening, FollowUpWindow followUp, Questions questions, Thinking thinking, Models models, SkillRuns skills, MorningBrief brief,
        Func<bool> makingWebsite, LastRequest lastRequest)
    {
        (_settings, _listening, _followUp, _questions, _thinking, _models, _skills, _brief, _makingWebsite, _lastRequest) =
            (settings, listening, followUp, questions, thinking, models, skills, brief, makingWebsite, lastRequest);
        listening.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Listening.State)) Changed(nameof(StatusText), nameof(StatusHint), nameof(StatusBrush), nameof(SystemStatus), nameof(RunningNow));
            else if (e.PropertyName == nameof(Listening.Heard)) Changed(nameof(StatusText));
        };
        followUp.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FollowUpWindow.Seconds)) Changed(nameof(StatusText)); };
        thinking.Shown += () => Changed(nameof(StatusText));
        skills.Changed += RunningChanged;
        brief.PropertyChanged += (_, _) => RunningChanged();
        lastRequest.Changed += () => Changed(nameof(LastHandled), nameof(RunningNow));
    }

    private void Changed(params ReadOnlySpan<string> names)
    {
        foreach (var name in names) Raise(name);
    }

    /// <summary>For what can change without anybody saying so.</summary>
    public void Refresh() => Changed(nameof(StatusText), nameof(StatusHint), nameof(SystemStatus), nameof(SpeakReplies), nameof(WakeWordOn));

    // ---------- the microphone ----------

    private static PolicyRules Rules => Policies.Current; // the settings with the organization's policy on top

    /// <summary>Another program may have taken it.</summary>
    public bool HotkeyAvailable { get; set; } = true;
    public bool ClaudeReady => _models.ClaudeReady;

    public string SystemStatus => _listening.State switch
    {
        MicState.Starting => "Starting",
        MicState.Muted or MicState.NotAccepted => "Microphone off",
        MicState.Unavailable => "No microphone",
        _ => ClaudeReady ? "Ready" : "Ready, without Claude",
    };

    public string StatusText => _listening.State switch
    {
        MicState.Starting => "Getting ready to listen…",
        MicState.Listening => Rules.WakeWord ? $"Listening for “{Wording.Capitalize(_settings.WakeWord)}”" : "Waiting for the hotkey",
        MicState.PushToTalk => "Listening… say a command",
        MicState.AskingClaude => _listening.Prefix.StartsWith("Hey Claude") ? "Listening for your question" : "Go ahead, I'm listening",
        MicState.FollowUp => _questions.Open is null ? $"Anything else? {_followUp.Seconds}" : $"I'm listening for your answer. {_followUp.Seconds}",
        MicState.Heard => $"Heard: “{_listening.Heard}”",
        MicState.Thinking => _thinking.Local || !_thinking.Busy ? "Thinking…" : "Asking Claude…", // the brief needs no model
        MicState.Speaking => "Speaking",
        MicState.Muted or MicState.NotAccepted => "Mic off",
        _ => "Microphone unavailable",
    };

    public string StatusHint => _listening.State switch
    {
        MicState.Starting => "Typing works already",
        MicState.Listening => HotkeyAvailable ? "Or press Ctrl + Alt + Space and talk" : "Say the wake word, or type",
        MicState.PushToTalk => "No wake word needed for the next few seconds",
        MicState.AskingClaude => "Say it, then pause",
        MicState.FollowUp => _questions.Open is null ? "Ask a follow-up without the wake word, or say “stop”" : "No wake word needed",
        MicState.Speaking => "Mic paused so it doesn’t hear itself",
        MicState.Thinking => "The reply will be spoken as it arrives",
        MicState.NotAccepted => "Press the mic button to turn it on",
        MicState.Muted => "Unmute to use your voice; typing still works",
        MicState.Unavailable => "Type commands instead",
        _ => "",
    };

    public Brush StatusBrush => (Brush)System.Windows.Application.Current.Resources[_listening.Off ? "DimGreenBrush" : _listening.State == MicState.Heard ? "PaleGreenBrush" : "NeonBrush"];

    // ---------- what's running, and what was ----------

    public void RunningChanged() => Changed(nameof(RunningNow));

    /// <summary>What VoiceDash works on now, and with which model.</summary>
    public string RunningNow =>
        _skills.Current is { } run ? $"Running: {run.Skill.SpokenName}{(run.Model is { } m ? $", with {m}" : "")}"
        : _brief.Preparing ? "Running: morning brief, without a model"
        : _makingWebsite() ? "Making a website, with Claude"
        : _listening.State == MicState.Thinking ? _thinking.Local ? "Asking the local model" : _thinking.Busy ? "Asking Claude" : "Working"
        : "Nothing is running";

    /// <summary>Which model handled the last request, and what left the PC for it.</summary>
    public string LastHandled => _lastRequest.Text;

    // ---------- the owner's switches ----------

    /// <summary>The settings have changed, and have to be applied.</summary>
    public event Action? Switched;

    /// <summary>Speak replies out loud.</summary>
    public bool SpeakReplies
    {
        get => _settings.SpeakReplies;
        set { if (_settings.SpeakReplies == value) return; _settings.SpeakReplies = value; _settings.Save(); Switched?.Invoke(); }
    }

    /// <summary>Listen for the wake word.</summary>
    public bool WakeWordOn
    {
        get => Rules.WakeWord;
        set { if (Rules.WakeWord == value) return; _settings.WakeWordEnabled = value; _settings.Save(); Switched?.Invoke(); }
    }

    // ---------- the four panels ----------

    public static readonly IReadOnlyList<(string Id, string Title)> Panels = [("brief", "Today's brief"), ("timers", "Timers and reminders"), ("skills", "Skills"), ("memory", "Memory")];

    public bool ShowBriefPanel => Shows("brief");
    public bool ShowTimersPanel => Shows("timers");
    public bool ShowSkillsPanel => Shows("skills");
    public bool ShowMemoryPanel => Shows("memory");
    public bool Shows(string panel) => !_settings.HiddenPanels.Contains(panel);

    public void ShowPanel(string panel, bool show)
    {
        if (Shows(panel) == show) return;
        if (show) _settings.HiddenPanels.Remove(panel); else _settings.HiddenPanels.Add(panel);
        _settings.Save();
        Changed(nameof(ShowBriefPanel), nameof(ShowTimersPanel), nameof(ShowSkillsPanel), nameof(ShowMemoryPanel));
    }
}
