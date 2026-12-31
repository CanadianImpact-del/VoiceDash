using System.Diagnostics;
using System.Windows.Threading;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>
/// Who handled the last request, and what left the PC for it: a line on the dashboard. Whatever sends something notes it here when it does, so the line never
/// goes by what was only asked for. How a request went is kept in the history, without the words.
/// </summary>
internal sealed class LastRequest(History history, Dispatcher ui)
{
    // The history only takes short labels.
    public const string PageNotSent = "page not sent";
    public const string InContext = "answered in context"; // Claude was told the last answer

    public const string Claude = "Claude", Browser = "a website in your browser";

    private sealed class Request
    {
        public string? By { get; set; }
        public bool PassedOn { get; set; }
        public List<(string What, string To)> Sent { get; } = [];
    }

    private readonly AsyncLocal<Request?> _current = new(); // goes along with everything that's started for it
    private Request? _shown;

    public event Action? Changed;

    public string Text { get; private set; } = "";

    /// <summary>A phrase begins.</summary>
    public void Begin() => _current.Value = new();

    /// <summary>For what may also run by itself: that's a request of its own, unless there is a phrase it belongs to.</summary>
    public void Join() => _current.Value ??= new();

    // ---------- what goes out ----------

    /// <summary>It goes out now. This may come from any thread, and after the line is there: then the line changes.</summary>
    public void Sent(string what, string to)
    {
        if (_current.Value is not { } request) return; // nobody said anything, as with an update from the tray menu
        lock (request.Sent) if (!request.Sent.Contains((what, to))) request.Sent.Add((what, to));
        ui.BeginInvoke(() => { if (ReferenceEquals(request, _shown) && Line(request) != Text) Show(request); });
    }

    /// <summary>A page that VoiceDash reads itself. When that fails, it may have been refused before anything went out.</summary>
    public async Task<T> PageAsync<T>(Task<T> read)
    {
        var what = "at most a request for the page";
        try
        {
            var page = await read;
            what = "a request for the page";
            return page;
        }
        finally { Sent(what, "its website"); }
    }

    // ---------- who handles it ----------

    /// <summary>The phrase that's being handled went on to a model.</summary>
    public bool PassedOn => _current.Value is { PassedOn: true };

    /// <summary>It goes on to a model, and whoever sees to that calls <see cref="Route"/> when it's over.</summary>
    /// <returns>Its number in the history, since others may come before that.</returns>
    public long? PassOn()
    {
        Join();
        _current.Value!.PassedOn = true;
        return history.Current;
    }

    /// <summary>For a question that no other model gets.</summary>
    /// <param name="ask">Returns how it went.</param>
    public async Task ToClaudeAsync(Func<Task<string>> ask)
    {
        var (phrase, clock) = (PassOn(), Stopwatch.StartNew());
        var went = await ask();
        Route(Claude, clock.Elapsed, went, phrase);
    }

    /// <param name="phrase">Its number in the history. Left out, it's the one that's being handled.</param>
    public void Route(string route, TimeSpan took, string outcome, long? phrase = null)
    {
        if ((phrase ?? history.Current) is { } asked) history.Route(asked, route, outcome, took);
        var request = _current.Value ?? new();
        if (route == "parser" && request.By is not null) return; // whatever did it has said so itself
        request.By = route switch
        {
            "history" => "an earlier answer, without a model",
            "local" => "the local model",
            Claude => WentToClaude(request) ? Claude : "no model",
            _ => "a command, without a model",
        };
        Show(request);
    }

    /// <summary>For what says itself who does it, such as a skill. That may be long after the phrase.</summary>
    /// <param name="toClaude">What goes to Claude for it.</param>
    public void Handled(string by, string? toClaude = null)
    {
        var request = _current.Value ?? new();
        request.By = by;
        if (toClaude is not null) lock (request.Sent) request.Sent.Add((toClaude, Claude));
        Show(request);
    }

    private static bool WentToClaude(Request request) { lock (request.Sent) return request.Sent.Any(s => s.To == Claude); }

    private void Show(Request request)
    {
        (_shown, Text) = (request, Line(request));
        Changed?.Invoke();
    }

    private static string Line(Request request)
    {
        lock (request.Sent)
            return $"Last request: {request.By}. " + (request.Sent.Count == 0 ? "Nothing left this PC."
                : $"Left this PC: {string.Join("; ", request.Sent.GroupBy(s => s.To, s => s.What).Select(to => $"{Wording.JoinAnd(to.Distinct())}, to {to.Key}"))}.");
    }
}
