using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Who wants something, for the rules.</summary>
internal sealed class WhoAsks(StopSwitch stop)
{
    // Set while a phrase is carried out. They go along with everything the phrase starts, and with nothing else.
    private readonly AsyncLocal<bool> _aloud = new(), _followUp = new();

    /// <summary>The phrase was spoken, not typed.</summary>
    public bool Aloud { get => _aloud.Value; set => _aloud.Value = value; }
    /// <summary>It was said right after an answer, without the wake word.</summary>
    public bool FollowUp { get => _followUp.Value; set => _followUp.Value = value; }

    /// <summary>The owner, or a model that was asked for them, in the phrase that's being carried out.</summary>
    /// <param name="stop">From when they asked: a permit is no good any more once it's cancelled.</param>
    public Asker InPhrase(CommandSource source, CancellationToken stop) => new(source, Policies.Current, FollowUp, Unattended: false, Untrusted: false, stop);

    public Asker Owner => InPhrase(CommandSource.Voice, stop.Token);

    /// <summary>The owner's own click in VoiceDash's window, whatever is being said meanwhile.</summary>
    public Asker AtTheScreen => new(CommandSource.Typed, Policies.Current, FollowUp: false, Unattended: false, Untrusted: false, stop.Token);

    /// <summary>For what runs without anybody asking, such as the morning brief.</summary>
    public Asker ByItself => new(CommandSource.Skill, Policies.Current, FollowUp: false, Unattended: true, Untrusted: false, stop.Token);

    public static bool May(PolicyAction action, Asker by) => ActionPolicy.Decide(new PolicyRequest(action, by)).Decision == PolicyDecision.Allow;
}
