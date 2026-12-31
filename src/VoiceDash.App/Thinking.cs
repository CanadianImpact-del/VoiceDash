namespace VoiceDash.App;

/// <summary>What a model is doing for the owner. There's one such job at a time: the next one takes its place.</summary>
internal sealed class Thinking
{
    private CancellationTokenSource? _job;
    private int _searches;

    /// <summary>The screen has to say that a model is thinking.</summary>
    public event Action? Shown;
    /// <summary>And not any more.</summary>
    public event Action? Hidden;

    public bool Busy => _job is not null;
    /// <summary>It's the model on this PC, and not Claude.</summary>
    public bool Local { get; private set; }

    /// <summary>What was going on until now is cancelled.</summary>
    public CancellationTokenSource Begin() => Begin(new CancellationTokenSource());

    public CancellationTokenSource Begin(CancellationTokenSource job)
    {
        Cancel();
        return _job = job;
    }

    public void Cancel() => _job?.Cancel();

    /// <summary>It's over, and the screen says so. Unless a newer job has taken its place: then that's what the screen is about.</summary>
    public void End(CancellationTokenSource job)
    {
        if (!ReferenceEquals(_job, job)) return;
        (_job, Local) = (null, false);
        Hide();
    }

    public void Show(bool local) { Local = local; Show(); }
    public void Show() => Shown?.Invoke();
    public void Hide() => Hidden?.Invoke();

    // ---------- before a model is asked ----------

    /// <summary>The memory or the history is being searched.</summary>
    public bool Searching => _searches > 0;

    public async Task<T> SearchAsync<T>(Func<Task<T>> search)
    {
        _searches++;
        try { return await search(); }
        finally { _searches--; }
    }
}
