using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Which model handled the last request, and what left the PC for it: a line on the dashboard and, without the words, in the history.</summary>
internal sealed class LastRequest(History history)
{
    // The history only takes short labels.
    public const string PageNotSent = "page not sent";
    public const string InContext = "answered in context"; // Claude was told the last answer

    public event Action? Changed;

    public string Text { get; private set; } = "";

    /// <summary>The words of the last question for a model, for a feature it offers to build.</summary>
    public string? Asked { get; set; }

    /// <summary>The phrase that's being handled went on to a model.</summary>
    public bool PassedOn { get; set; }

    /// <summary>It goes on to a model, and whoever sees to that calls <see cref="Route"/> when it's over.</summary>
    /// <returns>Its number in the history, since others may come before that.</returns>
    public long? PassOn()
    {
        PassedOn = true;
        return history.Current;
    }

    /// <param name="phrase">Its number in the history. Left out, it's the one that's being handled.</param>
    public void Route(string route, TimeSpan took, string outcome, long? phrase = null)
    {
        if ((phrase ?? history.Current) is { } asked) history.Route(asked, route, outcome, took);
        HandledBy(route, outcome);
    }

    public void Handled(string by, params IEnumerable<string> sent)
    {
        var all = sent.Distinct().ToList();
        Text = $"Last request: {by}. {(all.Count == 0 ? "Nothing left this PC." : $"Left this PC: {string.Join("; ", all)}.")}";
        Changed?.Invoke();
    }

    /// <summary>What a command or tool sends out by itself. Both go by their names in the log.</summary>
    public static IEnumerable<string> SentBy(string name)
    {
        var word = name.Split([' ', '+'])[0];
        var sends = word == nameof(CommandKind.Weather) ? ToolRegistry.ToWeather
            : (ToolRegistry.Find(word) ?? (Enum.TryParse<CommandKind>(word, out var spoken) ? ToolRegistry.Find(spoken) : null))?.Sends;
        return sends is null ? [] : [sends];
    }

    private void HandledBy(string route, string outcome)
    {
        var words = outcome.Split(' ')[0];
        switch (route)
        {
            case "history": Handled("an earlier answer, without a model"); break;
            case "local": Handled("the local model", SentBy(words)); break;
            case "Claude" when outcome == PageNotSent: Handled("no model", "at most a request for the page, to its website"); break;
            case "Claude":
                bool held = outcome.StartsWith("held back", StringComparison.Ordinal) || outcome.StartsWith("turned off", StringComparison.Ordinal) || outcome.StartsWith("not set up", StringComparison.Ordinal);
                Handled(held ? "no model" : "Claude", held ? [] : [outcome.StartsWith("page question", StringComparison.Ordinal) ? "your question and the page, to Claude" : outcome.StartsWith(InContext, StringComparison.Ordinal) ? "your question and the answer before it, to Claude" : "your question, to Claude"]);
                break;
            // Skills and the brief say it themselves.
            default: if (!words.Contains(nameof(CommandKind.Skill), StringComparison.Ordinal) && !words.Contains(nameof(CommandKind.Brief), StringComparison.Ordinal) && words is not (nameof(CommandKind.MakeWebsite) or nameof(CommandKind.PlanWebsite) or nameof(CommandKind.StartWork))) Handled("a command, without a model", words.Split('+').SelectMany(SentBy)); break;
        }
    }
}
