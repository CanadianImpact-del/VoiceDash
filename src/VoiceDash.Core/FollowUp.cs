namespace VoiceDash.Core;

public enum FollowUpKind
{
    /// <summary>Not meant for VoiceDash, as far as can be told. Forgotten at once.</summary>
    Ignore,
    /// <summary>A question or a harmless command.</summary>
    Accept,
    /// <summary>A command that needs the wake word.</summary>
    NeedsName,
    /// <summary>"Stop", "that's all".</summary>
    Close,
}

/// <summary>
/// What counts right after an answer, when no wake word is needed. Anyone in the room may be talking then, so only a question
/// or something harmless gets through, and only when it looks like one.
/// </summary>
public static class FollowUp
{
    public const int DefaultSeconds = 8, FewestSeconds = 3, MostSeconds = 15;

    private static readonly HashSet<string> Done =
        ["stop", "that's all", "thats all", "that is all", "that's it", "that's it thanks", "that's all thanks", "that's all thank you", "never mind", "nevermind",
            "no thanks", "no thank you", "nothing", "nothing else", "i'm done", "we're done", "stop listening", "be quiet", "quiet", "no", "cancel", "goodbye"];

    private static readonly HashSet<string> Questions =
        ["what", "what's", "whats", "who", "who's", "when", "when's", "where", "where's", "why", "how", "how's", "which", "whose", "is", "are", "was", "were", "can", "could",
            "do", "does", "did", "will", "would", "should", "has", "have", "tell", "explain", "define", "compare", "describe", "give", "say", "translate", "spell", "calculate"];
    private static readonly HashSet<string> Leads = ["and", "but", "so", "okay", "ok", "then", "also", "well", "or"];

    /// <summary>"Stop", "never mind".</summary>
    public static bool IsDone(string said) => Done.Contains(TextNormalizer.Normalize(said));

    public static FollowUpKind Judge(string heard, CommandParser parser)
    {
        if (Transcript.IsPhantom(heard)) return FollowUpKind.Ignore;
        var text = TextNormalizer.Normalize(Transcript.RemoveTags(heard));
        if (Done.Contains(text)) return FollowUpKind.Close;
        var commands = parser.ParseAll(heard);
        if (commands.Any(c => c.Kind is CommandKind.None or CommandKind.Confirm or CommandKind.Deny)) return FollowUpKind.Ignore;
        if (commands.Any(c => !ActionPolicy.FineWithoutName(c)))
            // Talk that happens to begin like a command ("open the door for him, would you") isn't worth a remark.
            return text.Split(' ').Length <= 8 ? FollowUpKind.NeedsName : FollowUpKind.Ignore;
        return commands.All(c => c.Kind != CommandKind.AskClaude) || LooksLikeAQuestion(text) ? FollowUpKind.Accept : FollowUpKind.Ignore;
    }

    /// <summary>Three words or more, beginning the way questions do: "and what about tomorrow".</summary>
    private static bool LooksLikeAQuestion(string text)
    {
        var words = text.Split(' ');
        int first = 0;
        while (first < words.Length && Leads.Contains(words[first])) first++;
        return words.Length is >= 3 and <= 60 && words.Length - first >= 2 && Questions.Contains(words[first]);
    }

    /// <summary>The setting: the user's choice, or what fits the profile.</summary>
    public static bool IsOn(bool? chosen, PolicyProfile profile) => chosen ?? profile == PolicyProfile.Developer;
}
