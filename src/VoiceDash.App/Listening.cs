namespace VoiceDash.App;

public enum MicState { NotAccepted, Listening, PushToTalk, AskingClaude, FollowUp, Heard, Thinking, Speaking, Muted, Unavailable }

/// <summary>What the microphone is up to. The screen and the tray icon show it.</summary>
internal sealed class Listening : Observable
{
    private MicState _state = MicState.Listening;
    private string _heard = "", _draft = "";
    private bool _muted, _live;
    private int _level;

    public MicState State { get => _state; set => Set(ref _state, value); }
    /// <summary>Nothing said is heard now, for whatever reason.</summary>
    public bool Off => State is MicState.Muted or MicState.Unavailable or MicState.NotAccepted;

    /// <summary>Is sound from the microphone being used right now? For the sign on screen and the tray icon.</summary>
    public bool MicLive { get => _live; set => Set(ref _live, value); }
    public bool Muted { get => _muted; set => Set(ref _muted, value); }
    public int Level { get => _level; set => Set(ref _level, value); }

    /// <summary>What the user is saying right now, shown live in the command box. Empty when they aren't talking.</summary>
    public string Draft { get => _draft; set => Set(ref _draft, value); }
    /// <summary>The last words that were for VoiceDash.</summary>
    public string Heard { get => _heard; set => Set(ref _heard, value); }
    /// <summary>"Dwayne, " or "Hey Claude, " when that was all: the next words belong after it. Otherwise empty.</summary>
    public string Prefix { get; set; } = "";
}
