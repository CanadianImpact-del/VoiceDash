using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The features that live in classes of their own.</summary>
internal sealed partial class CommandCenter
{
    private readonly WindowWork _windows;
    internal readonly Abilities _abilities; // the tests look at what there is
    private readonly Phrases _phrases;
    private readonly Websites _websites;
    private readonly Jobs _jobs;
    private readonly Builds _builds;
    private readonly EarlierAnswers _earlier;
    private readonly SkillRuns _skillRuns;
    private readonly BriefReader _briefReader;
    internal readonly Planner _planner; // the tests wait until it's ready

    // For the window and its pages, which show what's in them.
    public LogLines Log { get; } = [];
    public Speaking Speaking { get; }
    public Listening Listening { get; } = new();
    public FollowUpWindow FollowUp { get; } = new();
    public Dashboard Dashboard { get; }
    public Readouts Readouts { get; }
    public AppList Apps { get; }
    public Opener Opener { get; }
    public Timers Timers { get; }
    public IReadOnlyList<ComingUp> Upcoming => Timers.Upcoming;
    public Notebook Notebook { get; }
    public TidyNotes Tidy { get; }
    public KeptAnswers Kept { get; }
    public SkillList Skills { get; }
    public SkillStarter Starter { get; }
    public MorningBrief Brief { get; }
}
