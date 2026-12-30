namespace VoiceDash.Core.Tests;

/// <summary>Who asks, for tests: somebody on a PC with nothing special set, unless a test says otherwise.</summary>
internal static class Asking
{
    public static readonly PolicyRules Developer = PolicyRules.From(new UserChoices()), Restricted = PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted });

    public static Asker By(CommandSource source, PolicyRules? rules = null, bool followUp = false, bool unattended = false, bool untrusted = false) =>
        new(source, rules ?? Developer, followUp, unattended, untrusted);
}
