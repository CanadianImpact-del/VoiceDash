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
    private readonly SkillStarter _skillStarter;
    private readonly BriefReader _briefReader;
    internal readonly Planner _planner; // the tests wait until it's ready

    // For the pages, which show what's in them.
    public Opener Opener { get; }
    public Timers Timers { get; }
    public Notebook Notebook { get; }
    public TidyNotes Tidy { get; }
    public KeptAnswers Kept { get; }
    public SkillList Skills { get; }
    public MorningBrief Brief { get; }
}
