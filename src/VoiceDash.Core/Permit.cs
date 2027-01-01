namespace VoiceDash.Core;

/// <summary>
/// The owner said yes to one thing: with a click on its card or, before an app is closed, in words. Only the gates that wait for the
/// answer make one, and it's good once.
/// </summary>
public sealed class Approval
{
    private readonly PolicyAction _action;
    private int _used;

    internal Approval(PolicyAction action, PolicyDecision covers) => (_action, Covers) = (action, covers);

    /// <summary>The strictest thing the rules can want that this is good for. Words don't stand in for a click.</summary>
    internal PolicyDecision Covers { get; }

    internal bool Use(PolicyAction action) => action == _action && Interlocked.Exchange(ref _used, 1) == 0;
}

/// <summary>
/// The rules allow something, for whoever asked: once, and only for a while. All that changes something outside VoiceDash wants to see one of these,
/// and nobody can make one but <see cref="Ruling"/>, which asks the rules. So code that forgot to ask them doesn't compile.
/// </summary>
public sealed class Permit
{
    private readonly PolicyRequest _request;
    private readonly PolicyDecision _covers;
    private readonly DateTime _until; // by the clock, so that the time the PC slept counts too
    private int _used;

    /// <param name="until">For a part of something else: when that ends.</param>
    internal Permit(PolicyRequest request, PolicyDecision covers, DateTime? until = null)
    {
        var own = DateTime.UtcNow + ActionPolicy.LastsFor(request.Action);
        (_request, _covers, _until) = (request, covers, until < own ? until.Value : own);
    }

    public Asker By => _request.By;
    public PolicyAction For => _request.Action;

    /// <summary>For typing words. Then the rules have looked at the box that they go into, or at the Claude Code window.</summary>
    public bool ForWords => _request.Action is PolicyAction.TypeText or PolicyAction.CodeApprove or PolicyAction.CodeReview;

    /// <summary>
    /// The last thing before it's done, by the code that does it. Throws <see cref="InputRefusedException"/> when this permit is for something
    /// else, was used already or is too old, when the owner has pressed Stop since, or when the rules don't allow it with what's known by now.
    /// </summary>
    /// <param name="now">The rules in force by now.</param>
    public void Check(PolicyAction action, PolicyRules now, WindowInfo? window = null, string? text = null, string? key = null, string? app = null, Uri? site = null)
    {
        if (action != _request.Action) throw new InputRefusedException("That's something else than what was allowed, so I didn't do it.");
        Demand(_request with
        {
            By = By with { Rules = now },
            Window = window ?? _request.Window,
            Text = text ?? _request.Text,
            Key = key ?? _request.Key,
            App = app ?? _request.App,
            Site = site ?? _request.Site,
        });
        if (Interlocked.Exchange(ref _used, 1) != 0) throw new InputRefusedException("I was allowed to do that once, and I did.");
    }

    /// <summary>
    /// For what comes with it, such as the page that “open YouTube” means. The rules are asked about that too, for the same asker, and this
    /// throws when they don't allow it. The owner's yes, if they were asked for one, was for all of it.
    /// </summary>
    public Permit Also(PolicyAction action, WindowInfo? window = null, FieldInfo? field = null, string? text = null, string? app = null) =>
        Demand(new(action, By, window, field, text, App: app));

    /// <summary>One more like it, for what goes through the same door several times, such as ten new tabs. The rules are asked again.</summary>
    public Permit Again() => Demand(_request);

    /// <summary>Throws <see cref="InputRefusedException"/> when the owner has pressed Stop since this was asked for, or when that's too long ago.</summary>
    public void StillWanted()
    {
        if (By.Stop.IsCancellationRequested) throw new InputRefusedException("I didn't do that, because you pressed Stop.");
        if (DateTime.UtcNow > _until) throw new InputRefusedException("That took too long, so I left it. Ask me again if you still want it.");
    }

    private Permit Demand(PolicyRequest request)
    {
        StillWanted();
        var result = ActionPolicy.Decide(request);
        return result.Decision <= _covers ? new(request, _covers, _until) : throw new InputRefusedException(result.Reason);
    }
}

/// <summary>What the rules said to a request, for whoever is to carry it out.</summary>
/// <param name="Given">Null when it's refused, or as long as the owner has to say yes first.</param>
public sealed record Ruling(PolicyRequest Request, PolicyResult Result, Permit? Given)
{
    public Asker By => Request.By;
    public bool Refused => Result.Decision == PolicyDecision.Block;

    /// <summary>For what needs no yes. Throws <see cref="InputRefusedException"/> when it does need one, or is refused.</summary>
    public Permit Permit => Given ?? throw new InputRefusedException(Result.Reason);

    /// <summary>The owner was asked, and said yes. Its time begins now, however long they took.</summary>
    public Permit With(Approval yes) => On(Request, yes).Permit;

    /// <summary>Asks the rules.</summary>
    /// <param name="yes">The owner's answer, when they were asked.</param>
    public static Ruling On(PolicyRequest request, Approval? yes = null)
    {
        var result = ActionPolicy.Decide(request);
        var covers = yes?.Use(request.Action) == true ? yes.Covers : PolicyDecision.Allow; // nothing covers what's blocked
        return new(request, result, result.Decision <= covers ? new Permit(request, covers) : null);
    }
}
