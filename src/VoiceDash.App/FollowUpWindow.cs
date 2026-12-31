namespace VoiceDash.App;

/// <summary>The seconds after an answer in which no wake word is needed.</summary>
internal sealed class FollowUpWindow : Observable
{
    private bool _open;
    private int _seconds;
    private double _share;

    public bool Open { get => _open; set => Set(ref _open, value); }
    /// <summary>For the countdown on screen: seconds left, and 1 down to 0.</summary>
    public int Seconds { get => _seconds; set => Set(ref _seconds, value); }
    public double Share { get => _share; set => Set(ref _share, value); }
}
