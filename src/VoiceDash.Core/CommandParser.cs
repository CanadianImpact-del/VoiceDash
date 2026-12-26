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
        ["yes", "yeah", "yep", "yup", "sure", "do it", "confirm", "ok", "okay", "yes please", "go ahead",
         "yes do it", "yes go ahead", "yes close it", "yeah do it", "yeah sure", "yes sure", "yes confirm"];
    private static readonly HashSet<string> No =
        ["no", "nope", "cancel", "don't", "dont", "stop", "never mind", "nevermind", "no thanks",
         "no thank you", "no cancel", "nope cancel", "no don't", "no dont", "no stop", "no never mind", "cancel that"];
    private static readonly HashSet<string> Show =
        ["show dashboard", "show the dashboard", "open dashboard", "open the dashboard", "show voicedash", "open voicedash"];
    private static readonly HashSet<string> Hide =
        ["hide", "hide dashboard", "hide the dashboard", "minimize", "go away"];
    private static readonly HashSet<string> Reset =
        ["new conversation", "start over", "reset conversation", "clear conversation"];
    private static readonly HashSet<string> Time =
        ["time", "the time", "what time is it", "what's the time", "whats the time", "what is the time", "tell me the time",
         "current time", "what time is it now", "what's the time now"];
    private static readonly HashSet<string> Date =
        ["date", "the date", "what's the date", "whats the date", "what is the date", "tell me the date", "today's date",
         "what's today's date", "what is today's date", "what day is it", "what day is today", "what's today", "what is today",
         "what's the date today", "what is the date today", "tell me today's date"];
    private static readonly HashSet<string> Here =
        ["here", "outside", "today", "now", "right now", "tomorrow", "this week", "my area", "my location", "where i am", "me"];
    private static readonly HashSet<string> Deictic = ["this", "that", "it", "these", "those"];
    private static readonly string[] SearchPrefixes =
        ["search the web for ", "search online for ", "search duckduckgo for ", "search google for ", "search the internet for ",
         "search for ", "look up ", "google ", "search "];
    private static readonly string[] SearchSuffixes =
        [" online", " on the web", " on the internet", " on duckduckgo", " on google"];
    private static readonly Regex WeatherWords = new(@"\b(weather|temperature|forecast)\b", RegexOptions.CultureInvariant);
    // Greedy start, so the last "in/for/at" wins: "weather for tomorrow in toronto" -> "toronto".
    private static readonly Regex WeatherPlace = new(@"^.*\b(?:in|for|at|near)\s+(.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex LookUp = new(@"^look (.+) up$", RegexOptions.CultureInvariant);
    private static readonly Regex NewTab = new(
        @"^(?:(?:open|start|make|create|give me)\s+)?(?:a\s+|another\s+)?new\s+(?:(?<b>\w+)\s+)?tab(?:\s+(?:in|on)\s+(?<b2>.+))?$", RegexOptions.CultureInvariant);
    private static readonly Regex CloseTab = new(@"^(?:close|shut)\s+(?:this|the|that|current|my)?\s*(?:current\s+)?tab$", RegexOptions.CultureInvariant);
    private static readonly Regex GoTo = new(@"^(?:go\s+to|visit|navigate\s+to|take\s+me\s+to|browse\s+to|pull\s+up)\s+(.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex InNewTab = new(@"^(?:open|launch|load|show|start)\s+(.+?)\s+in\s+(?:a\s+)?new\s+tab$", RegexOptions.CultureInvariant);
    private static readonly Regex OpenDomain = new(
        @"^(?:open|launch|load)\s+(.+\s(?:dot\s+)?(?:com|org|net|ca|io|tv|gov|edu|ai|dev|co\s+uk))$", RegexOptions.CultureInvariant);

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
        if (Time.Contains(text)) return new VoiceCommand(CommandKind.Time);
        if (Date.Contains(text)) return new VoiceCommand(CommandKind.Date);
        // Websites before search and weather: "take me to the weather network" is a site.
        foreach (var site in new[] { InNewTab.Match(text), GoTo.Match(text), OpenDomain.Match(text) })
            if (site.Success) return new VoiceCommand(CommandKind.OpenWebsite, site.Groups[1].Value);
        if (TrySearch(text, out var query)) return new VoiceCommand(CommandKind.Search, query);
        if (TryWeather(text, out var place)) return new VoiceCommand(CommandKind.Weather, place);

        var tab = NewTab.Match(text);
        if (tab.Success)
        {
            var browser = tab.Groups["b2"].Success ? tab.Groups["b2"].Value : tab.Groups["b"].Success ? tab.Groups["b"].Value : null;
            return new VoiceCommand(CommandKind.NewTab, browser);
        }
        if (CloseTab.IsMatch(text)) return new VoiceCommand(CommandKind.CloseTab);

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

    /// <summary>"search for X", "look X up", "google X"... query is null for "search this" (use the clipboard).</summary>
    private static bool TrySearch(string text, out string? query)
    {
        query = null;
        if (text is "search" or "look it up" or "look this up" or "look that up" or "search it" or "search this" or "search that")
            return true;

        string? rest = null;
        var lookUp = LookUp.Match(text);
        if (lookUp.Success) rest = lookUp.Groups[1].Value;
        else
        {
            foreach (var prefix in SearchPrefixes)
            {
                if (text.StartsWith(prefix, StringComparison.Ordinal)) { rest = text[prefix.Length..]; break; }
            }
        }
        if (rest is null) return false;

        bool trimmed;
        do
        {
            trimmed = false;
            foreach (var suffix in SearchSuffixes)
            {
                if (rest.EndsWith(suffix, StringComparison.Ordinal) && rest.Length > suffix.Length)
                {
                    rest = rest[..^suffix.Length];
                    trimmed = true;
                }
            }
        } while (trimmed);

        rest = rest.Trim();
        query = rest.Length == 0 || Deictic.Contains(rest) ? null : rest;
        return true;
    }

    /// <summary>Anything about the weather. place is null for "here" (the user's home city).</summary>
    private static bool TryWeather(string text, out string? place)
    {
        place = null;
        if (!WeatherWords.IsMatch(text)) return false;

        var m = WeatherPlace.Match(text);
        if (!m.Success) return true;

        var p = m.Groups[1].Value.Trim();
        foreach (var tail in new[] { " today", " right now", " now", " tomorrow", " this week", " outside" })
            if (p.EndsWith(tail, StringComparison.Ordinal) && p.Length > tail.Length) p = p[..^tail.Length];
        place = Here.Contains(p) || WeatherWords.IsMatch(p) ? null : p;
        return true;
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
