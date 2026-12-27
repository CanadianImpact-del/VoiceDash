namespace VoiceDash.Core;

/// <summary>Notices when everything said arrives very quietly, or Windows has the microphone turned down. Says so once.</summary>
public sealed class QuietMicrophone
{
    public const double Quiet = -46;     // decibels below the loudest possible; normal speech at a desk is around -25
    public const int Phrases = 4, LowInput = 15; // percent
    private int _row;
    private bool _said;

    /// <summary>True when the user should be told now.</summary>
    public bool Heard(double level)
    {
        if (_said || double.IsNegativeInfinity(level)) return false;
        _row = level < Quiet ? _row + 1 : 0;
        return _said = _row >= Phrases;
    }

    public bool Input((int Percent, bool Muted)? windows) =>
        !_said && windows is { } w && (_said = w.Muted || w.Percent < LowInput);
}
