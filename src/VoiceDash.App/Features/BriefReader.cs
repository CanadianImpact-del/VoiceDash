using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>Reads the morning brief out loud. One that was made by itself is offered first, once somebody is there: what's in it isn't said unasked.</summary>
/// <param name="idle">Nothing is being said, asked, answered or carried out.</param>
internal sealed class BriefReader(MorningBrief brief, IWindowsControls windows, Understanding understanding, Thinking thinking, StopSwitch stop, Questions questions, Speaking speaking, TimeProvider clock, Func<bool> idle)
{
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(30);

    private DateOnly? _waiting; // the day of a brief that's ready and hasn't been offered yet
    private int _tries;
    private bool _reading;

    private DateTimeOffset Now => clock.GetLocalNow();

    /// <summary>One was made just now, by itself.</summary>
    public void OfferSoon() => (_waiting, _tries) = (brief.Day, 0);
    public void DontOffer() => _waiting = null;

    /// <summary>Called every second.</summary>
    public void Tick()
    {
        if (_waiting is null) return;
        if (_waiting != brief.Day) { _waiting = null; return; } // its day is over
        if (brief.Preparing || !idle() || windows.Locked || windows.DoNotDisturb || windows.MicUsedByOtherApp) return;
        // Made hours ago, or before the network was back after sleep.
        bool retry = brief.Today is { NotChecked.Count: > 0 } b && _tries < 3 && Now - b.At > TimeSpan.FromSeconds(30);
        if (retry || brief.Today is null || Now - brief.Today.At > Stale) { _tries++; _ = brief.PrepareAsync(); return; }
        if (brief.Today.NotChecked.Count > 0 && _tries < 3) return; // the next try is about to come
        _waiting = null;
        const string ready = "Your morning brief is ready.";
        speaking.Notify("Morning brief", ready + " It's on the dashboard.");
        speaking.NotAnAnswer();
        questions.Ask(ready + " Shall I read it?", said => TextNormalizer.Normalize(said) is "skip" or "skip it" or "not now" or "later" ? () => speaking.Reply("Okay.")
            : understanding.YesNo(() => stop.Unwaited(ReadAsync()), () => speaking.Reply("Okay."))(said), buttons: true);
    }

    /// <summary>Reads today's, made just now if need be.</summary>
    public async Task<bool> ReadAsync()
    {
        _waiting = null;
        if (brief.Today is not { } today || Now - today.At > Stale || today.NotChecked.Count > 0 && Now - today.At > TimeSpan.FromMinutes(1))
        {
            thinking.Show();
            try { today = await stop.UnlessPressed(brief.PrepareAsync()); }
            finally { if (!thinking.Busy) thinking.Hide(); } // a question may have come meanwhile
        }
        _reading = true;
        speaking.Reply(today.Spoken);
        return true;
    }

    /// <summary>The voice has stopped.</summary>
    public void Silent() => _reading = false;

    /// <summary>"Skip" while the brief is being read or offered. Otherwise it means the next song.</summary>
    public bool Skip(string text)
    {
        if (TextNormalizer.Normalize(understanding.WithoutName(text)) is not ("skip" or "skip it" or "skip the brief" or "skip my brief") || !_reading || !speaking.Silence()) return false;
        _reading = false;
        return true;
    }
}
