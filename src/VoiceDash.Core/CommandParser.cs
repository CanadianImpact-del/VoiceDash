using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Maps a recognized phrase to a command. Anything it doesn't know goes to Claude.</summary>
public sealed class CommandParser
{
    private static readonly string[] LaunchVerbs = ["open", "launch", "start", "run", "fire up", "load"];
    private static readonly string[] CloseVerbs = ["close", "quit", "exit", "kill", "stop", "shut down"];
    private static readonly string[] LeadingFillers =
        ["please", "can you", "could you", "would you", "will you", "go ahead and", "i want to", "i'd like to"];
    private static readonly string[] TrailingFillers = ["please", "for me", "now"];
    private static readonly string[] TargetPrefixes = ["the ", "my "];
    private static readonly string[] TargetSuffixes = [" app", " application", " program"];

    private static readonly HashSet<string> Yes =
        ["yes", "yeah", "yep", "yup", "sure", "do it", "confirm", "ok", "okay", "yes please", "go ahead"];
    private static readonly HashSet<string> No =
        ["no", "nope", "cancel", "don't", "dont", "stop", "never mind", "nevermind", "no thanks"];
    private static readonly HashSet<string> Show =
        ["show dashboard", "show the dashboard", "open dashboard", "open the dashboard", "show voicedash", "open voicedash"];
    private static readonly HashSet<string> Hide =
        ["hide", "hide dashboard", "hide the dashboard", "minimize", "go away"];
    private static readonly HashSet<string> Reset =
        ["new conversation", "start over", "reset conversation", "clear conversation"];

    private static readonly Regex ClaudePrefix =
        new(@"^\s*(?:(?:hey|hi|ok|okay)[\s,]+)?claude\b[\s,.:!?]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly string _wakeWord;
    private readonly Regex _wakePrefix;

    public CommandParser(string wakeWord = "computer")
    {
        _wakeWord = TextNormalizer.Normalize(wakeWord);
        if (_wakeWord.Length == 0) throw new ArgumentException("Wake word can't be empty.", nameof(wakeWord));
        if (_wakeWord == "claude") throw new ArgumentException("\"Claude\" is reserved for questions to Claude.", nameof(wakeWord));

        var words = _wakeWord.Split(' ').Select(Regex.Escape);
        _wakePrefix = new Regex(@"^\s*(?:hey[\s,]+)?" + string.Join(@"[\s,]+", words) + @"\b[\s,.:!?]*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public VoiceCommand Parse(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return VoiceCommand.Nothing;

        var original = transcript;
        var wake = _wakePrefix.Match(original);
        if (wake.Success) original = original[wake.Length..];

        // "Hey Claude, ..." always goes to Claude, with the user's own wording kept.
        var claude = ClaudePrefix.Match(original);
        if (claude.Success)
        {
            var question = original[claude.Length..].Trim();
            return TextNormalizer.Normalize(question).Length == 0
                ? VoiceCommand.Nothing
                : new VoiceCommand(CommandKind.AskClaude, Text: question);
        }

        var text = TextNormalizer.Normalize(original);
        if (text.Length == 0) return VoiceCommand.Nothing;

        text = StripFillers(text);
        if (text.Length == 0) return VoiceCommand.Nothing;

        if (Yes.Contains(text)) return new VoiceCommand(CommandKind.Confirm);
        if (No.Contains(text)) return new VoiceCommand(CommandKind.Deny);
        if (Show.Contains(text)) return new VoiceCommand(CommandKind.ShowDashboard);
        if (Hide.Contains(text)) return new VoiceCommand(CommandKind.HideDashboard);
        if (Reset.Contains(text)) return new VoiceCommand(CommandKind.NewConversation);

        if (TryVerb(text, LaunchVerbs, out var launchTarget))
            return launchTarget is null ? VoiceCommand.Nothing : new VoiceCommand(CommandKind.Launch, launchTarget);
        if (TryVerb(text, CloseVerbs, out var closeTarget))
            return closeTarget is null ? VoiceCommand.Nothing : new VoiceCommand(CommandKind.Close, closeTarget);

        return new VoiceCommand(CommandKind.AskClaude, Text: original.Trim());
    }

    private static string StripFillers(string text)
    {
        bool changed;
        do
        {
            changed = false;
            foreach (var f in LeadingFillers)
            {
                if (text == f) return string.Empty;
                if (text.StartsWith(f + " ", StringComparison.Ordinal)) { text = text[(f.Length + 1)..]; changed = true; }
            }
            foreach (var f in TrailingFillers)
            {
                if (text.EndsWith(" " + f, StringComparison.Ordinal)) { text = text[..^(f.Length + 1)]; changed = true; }
            }
        } while (changed);
        return text;
    }

    /// <summary>True when text starts with a verb. target is null when nothing follows the verb.</summary>
    private static bool TryVerb(string text, string[] verbs, out string? target)
    {
        foreach (var verb in verbs)
        {
            if (text == verb) { target = null; return true; }
            if (!text.StartsWith(verb + " ", StringComparison.Ordinal)) continue;

            var rest = text[(verb.Length + 1)..];
            foreach (var p in TargetPrefixes)
                if (rest.StartsWith(p, StringComparison.Ordinal) && rest.Length > p.Length) rest = rest[p.Length..];
            foreach (var s in TargetSuffixes)
                if (rest.EndsWith(s, StringComparison.Ordinal) && rest.Length > s.Length) rest = rest[..^s.Length];

            rest = rest.Trim();
            target = rest.Length == 0 ? null : rest;
            return true;
        }
        target = null;
        return false;
    }
}
