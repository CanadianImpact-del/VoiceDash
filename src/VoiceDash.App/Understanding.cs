using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>What the owner's words mean, with the wake word they chose.</summary>
internal sealed class Understanding(AppSettings settings)
{
    public CommandParser Parser { get; private set; } = new(settings.WakeWord);

    public void ApplySettings() => Parser = new CommandParser(settings.WakeWord);

    /// <summary>"Dwayne, ", for telling the owner what they can say.</summary>
    public string Name => Hearing.WakePrefix(settings.WakeWord);

    public string WithoutName(string text) => Parser.WithoutWakeWord(text);

    /// <summary>For a question that's answered with yes or no, in whichever words. Anything else is no answer.</summary>
    public Func<string, Action?> YesNo(Action yes, Action? no = null) => text => Parser.Parse(text).Kind switch
    {
        CommandKind.Confirm => yes,
        CommandKind.Deny => no ?? (() => { }),
        _ => null,
    };
}
