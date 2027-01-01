using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Volume, any media player, brightness, battery, locking, timers and reminders.</summary>
public static partial class EverydayCommands
{
    private const string Sound = @"(?:(?:the|my|your)\s+)?(?:(?:system|pc|computer|speaker|speakers)\s+)?(?:volume|sound|audio)";
    private const string Much = @"(?:\s+(?:a\s+(?:little\s+)?bit|a\s+little|a\s+lot|more|some\s+more))?";

    [GeneratedRegex(@"^(?:(?:turn|crank|bring|put)\s+(?:it|" + Sound + @"|(?:the|my)\s+music)\s+up|(?:turn|crank)\s+up\s+(?:it|" + Sound + @"|the\s+music)|(?:raise|increase)\s+" + Sound + @"|" + Sound + @"\s+up|(?:make\s+it\s+)?louder)" + Much + "$")] private static partial Regex VolumeUp();
    [GeneratedRegex(@"^(?:(?:turn|bring|put)\s+(?:it|" + Sound + @"|(?:the|my)\s+music)\s+down|turn\s+down\s+(?:it|" + Sound + @"|the\s+music)|(?:lower|decrease|reduce)\s+" + Sound + @"|" + Sound + @"\s+down|(?:make\s+it\s+)?quieter|(?:make\s+it\s+)?softer)" + Much + "$")] private static partial Regex VolumeDown();
    [GeneratedRegex(@"^(?:(?:set|change|turn|put|raise|lower|increase|reduce|bring)\s+(?:up\s+|down\s+)?)?" + Sound + @"\s+(?:(?:up|down)\s+)?(?:to|at)?\s*(?<n>.+?)(?:\s+(?:percent|per\s+cent))?$")] private static partial Regex VolumeSet();
    [GeneratedRegex(@"^(?:mute|mute\s+(?:it|" + Sound + @"|(?:the|my)\s+(?:pc|computer|speakers?|music)|everything)|turn\s+(?:off\s+" + Sound + "|" + Sound + @"\s+off))$")] private static partial Regex Mute();
    [GeneratedRegex(@"^(?:unmute|unmute\s+(?:it|" + Sound + @"|(?:the|my)\s+(?:pc|computer|speakers?|music)|everything)|turn\s+(?:on\s+" + Sound + "|" + Sound + @"\s+(?:back\s+)?on))$")] private static partial Regex Unmute();
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+" + Sound + @"(?:\s+(?:at|set\s+to|level))?|how\s+loud\s+is\s+(?:it|" + Sound + "))$")] private static partial Regex VolumeAsk();

    private const string Player = @"(?:(?:the|this|that|my)\s+)?(?:video|movie|film|show|episode|podcast|audiobook|media|player|clip|stream)";
    [GeneratedRegex(@"^(?:(?<pause>(?:pause|stop\s+playing|stop)\s+" + Player + @"|pause\s+(?:everything|it|this|that|playback))" +
        @"|(?<play>(?:play|resume|unpause|continue)\s+" + Player + @"|(?:resume|unpause)\s+(?:it|this|that))" +
        @"|(?<next>next|skip\s+(?:it|this|that|ahead)|(?:(?:play|go\s+to|skip\s+to)\s+)?(?:the\s+)?next\s+(?:one|video|episode|clip|chapter)|skip\s+" + Player + @")" +
        @"|(?<previous>previous|(?:(?:play|go\s+(?:back\s+)?to)\s+)?(?:the\s+)?(?:previous|last)\s+(?:one|video|episode|clip|chapter)))$")]
    private static partial Regex Media();

    private const string Bright = @"(?:(?:the|my)\s+)?(?:(?:screen|display|monitor)\s+)?brightness";
    private const string Screen = @"(?:the|my)\s+(?:screen|display|monitor)";
    [GeneratedRegex(@"^(?:turn\s+(?:up\s+" + Bright + "|" + Bright + @"\s+up)|(?:raise|increase)\s+" + Bright + "|" + Bright + @"\s+up|(?:make\s+(?:it|" + Screen + @")\s+)?brighter|brighten\s+(?:it|" + Screen + "))" + Much + "$")] private static partial Regex BrightUp();
    [GeneratedRegex(@"^(?:turn\s+(?:down\s+" + Bright + "|" + Bright + @"\s+down)|(?:lower|decrease|reduce)\s+" + Bright + "|" + Bright + @"\s+down|(?:make\s+(?:it|" + Screen + @")\s+)?(?:dimmer|darker)|dim\s+(?:it|" + Screen + "))" + Much + "$")] private static partial Regex BrightDown();
    [GeneratedRegex(@"^(?:(?:set|change|turn|put|raise|lower)\s+(?:up\s+|down\s+)?)?" + Bright + @"\s+(?:(?:up|down)\s+)?(?:to|at)?\s*(?<n>.+?)(?:\s+(?:percent|per\s+cent))?$")] private static partial Regex BrightSet();

    [GeneratedRegex(@"^(?:battery(?:\s+(?:level|life|status|percentage))?|(?:what(?:'s|\s+is)|check|tell\s+me)\s+(?:the|my)\s+battery(?:\s+(?:level|life|status|percentage|at))?|how\s+much\s+(?:battery|charge|power)(?:\s+(?:life|charge|power))?(?:\s+(?:is\s+left|do\s+i\s+have(?:\s+left)?|is\s+there|left))?|how(?:'s|\s+is)\s+(?:the|my)\s+battery(?:\s+doing)?|(?:is|am)\s+(?:it|i|the\s+(?:laptop|computer|pc))\s+(?:charging|plugged\s+in))$")] private static partial Regex Battery();
    [GeneratedRegex(@"^lock(?:\s+(?:it|up|(?:(?:the|my|this)\s+)?(?:pc|computer|laptop|screen|windows|machine)))$")] private static partial Regex Lock();

    private const string SetVerb = @"(?:set|start|make|create|give\s+me|run|begin|add|put\s+on)";
    [GeneratedRegex(@"^(?:" + SetVerb + @"\s+)?(?:(?:a|an|the|another|me\s+a)\s+)?(?<n1>.*?)\s*timer(?:\s+(?:called|named|for\s+(?:the|my))\s+(?<name>.+?)\s+(?:for|of)\s+(?<d1>.+)|\s+(?:for|of)\s+(?<d2>.+))?$")] private static partial Regex TimerStart();
    [GeneratedRegex(@"^time\s+(?<d>.+)$")] private static partial Regex TimeFor();
    [GeneratedRegex(@"^(?:(?<d>.+?)\s+)?(?:called|named|for\s+(?:the|my))\s+(?<name>.+)$")] private static partial Regex DurationThenName();
    [GeneratedRegex(@"^(?:how\s+(?:long|much\s+(?:longer|more\s+time|time))(?:\s+(?:is|do\s+i\s+have|have\s+i\s+got))?(?:\s+(?:left|remaining))?(?:\s+(?:on|for)\s+(?:(?:the|my)\s+)?(?<n>.*?)\s*timers?)?|(?:what|which)\s+timers\s+(?:are\s+(?:running|set|on)|do\s+i\s+have)|(?:list|show|check|read)\s+(?:me\s+)?(?:(?:the|my|all)\s+)*(?<n>.*?)\s*timers?|my\s+timers|when\s+(?:is|does)\s+(?:the|my)\s+(?<n>.*?)\s*timer\s+(?:done|over|end|go\s+off|up))$")] private static partial Regex TimerLeft();
    [GeneratedRegex(@"^(?:cancel|stop|delete|remove|clear|end|turn\s+off|kill)\s+(?:(?<all>all)\s+)?(?:(?:of\s+)?(?:the|my|that|this)\s+)?(?<n>.*?)\s*(?:timer|(?<all>timers))$")] private static partial Regex TimerCancel();

    [GeneratedRegex(@"^(?:please\s+|can\s+you\s+|could\s+you\s+)*(?:remind\s+me|set\s+(?:me\s+)?a\s+reminder|add\s+a\s+reminder|make\s+a\s+reminder|create\s+a\s+reminder|(?:set|add|make|create)\s+(?:(?:me|some|any)\s+)*reminders(?=\W*$))\b[\s,]*(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex RemindMe();
    [GeneratedRegex(@"^(?:what\s+(?:reminders|are\s+my\s+reminders)(?:\s+(?:do\s+i\s+have|are\s+(?:set|there)))?|what\s+are\s+my\s+reminders|(?:list|show|read|check)\s+(?:me\s+)?(?:(?:the|my|all)\s+)*reminders|my\s+reminders|do\s+i\s+have\s+any\s+reminders|when\s+is\s+my\s+next\s+reminder)$")] private static partial Regex ReminderList();
    [GeneratedRegex(@"^(?:cancel|delete|remove|clear|forget)\s+(?:(?<all>all)\s+)?(?:(?:of\s+)?(?:the|my|that|this)\s+)?(?:(?<n>.+?)\s+reminder|(?:reminder|(?<all>reminders))(?:\s+(?:about|to|for)\s+(?<n>.+))?)$")] private static partial Regex ReminderCancel();

    [GeneratedRegex(@"\s+(?:to|about|that)\s+", RegexOptions.IgnoreCase)] private static partial Regex Joins();
    [GeneratedRegex(@"\b(?:in|at|on|by|tomorrow|today|tonight|next|this|noon|midnight|the\s+day\s+after|monday|tuesday|wednesday|thursday|friday|saturday|sunday" +
        @"|(?:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sept?(?:ember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)(?=\.?\s)" +
        @"|\w+(?=(?:\s+\w+){1,6}?\s+from\s+(?:now|today)\b))\b", RegexOptions.IgnoreCase)]
    private static partial Regex TimeBegins();

    /// <param name="text">Normalized, without the wake word and "please".</param>
    /// <param name="original">As said, for the words of a reminder.</param>
    public static VoiceCommand? Parse(string text, string original)
    {
        if (Sounds(text) is { } sound) return sound;
        if (Media().Match(text) is { Success: true } media)
            return new VoiceCommand(CommandKind.Media, new[] { "pause", "play", "next", "previous" }.First(a => media.Groups[a].Success));
        if (BrightUp().IsMatch(text)) return new VoiceCommand(CommandKind.Brightness, "up");
        if (BrightDown().IsMatch(text)) return new VoiceCommand(CommandKind.Brightness, "down");
        if (BrightSet().Match(text) is { Success: true } bright && Percent(bright.Groups["n"].Value) is { } light) return new VoiceCommand(CommandKind.Brightness, "set", Text: light);
        if (Battery().IsMatch(text)) return new VoiceCommand(CommandKind.Battery);
        if (Lock().IsMatch(text)) return new VoiceCommand(CommandKind.LockPc);
        return Reminders(text, original) ?? Timers(text);
    }

    private static VoiceCommand? Sounds(string text)
    {
        if (VolumeUp().IsMatch(text)) return new VoiceCommand(CommandKind.Volume, "up");
        if (VolumeDown().IsMatch(text)) return new VoiceCommand(CommandKind.Volume, "down");
        if (Mute().IsMatch(text)) return new VoiceCommand(CommandKind.Volume, "mute");
        if (Unmute().IsMatch(text)) return new VoiceCommand(CommandKind.Volume, "unmute");
        if (VolumeAsk().IsMatch(text)) return new VoiceCommand(CommandKind.Volume, "level");
        return VolumeSet().Match(text) is { Success: true } set && Percent(set.Groups["n"].Value) is { } level ? new VoiceCommand(CommandKind.Volume, "set", Text: level) : null;
    }

    /// <summary>"40", "forty", "max", "half" as a number from 0 to 100, or null.</summary>
    public static string? Percent(string said)
    {
        var w = SpokenTime.Words(said);
        if (w is ["max" or "maximum" or "full"] or ["the", "max" or "maximum"]) return "100";
        if (w is ["min" or "minimum"]) return "0";
        if (w is ["half"]) return "50";
        if (w is [.., "percent"]) w = w[..^1];
        return SpokenTime.Number(w, out int used) is >= 0 and <= 100 and var n && used > 0 && used == w.Length ? n.ToString() : null;
    }

    private static VoiceCommand? Timers(string text)
    {
        if (TimerCancel().Match(text) is { Success: true } cancel)
            return new VoiceCommand(CommandKind.Timer, cancel.Groups["all"].Success ? "cancel all" : "cancel", Text: Name(cancel.Groups["n"].Value));
        if (TimerLeft().Match(text) is { Success: true } left && text is not ("how long" or "how much time" or "how long is"))
            return new VoiceCommand(CommandKind.Timer, "left", Text: left.Groups["n"].Captures.Select(c => Name(c.Value)).FirstOrDefault(n => n is not null));
        if (TimeFor().Match(text) is { Success: true } time && SpokenTime.Duration(time.Groups["d"].Value) is { } only) return Start(only, null);
        if (TimerStart().Match(text) is not { Success: true } start) return null;

        var before = start.Groups["n1"].Value;
        var said = start.Groups["d1"].Success ? start.Groups["d1"].Value : start.Groups["d2"].Success ? start.Groups["d2"].Value : null;
        var name = start.Groups["name"].Success ? start.Groups["name"].Value : null;
        // "a 10 minute timer", "a 10 minute pasta timer", "a pasta timer for 10 minutes"
        var words = SpokenTime.Words(before);
        var length = SpokenTime.Duration(words, out int used);
        var rest = length is null ? before : string.Join(' ', words[used..]);
        if (rest.Length > 0) name ??= rest;
        if (said is not null)
        {
            if (SpokenTime.Duration(said) is { } plain) length = plain;
            else if (DurationThenName().Match(said) is { Success: true } both && SpokenTime.Duration(both.Groups["d"].Value) is { } first) (length, name) = (first, both.Groups["name"].Value);
            else if (length is null) return null; // not a length of time, so not for this
            else name ??= said;
        }
        bool asked = Regex.IsMatch(text, "^" + SetVerb + @"\b") || SpokenTime.Duration(words, out _) is not null || before.Length == 0 && length is not null;
        if (!asked || name is { Length: > 40 }) return null;
        return length is { } l ? Start(l, name) : new VoiceCommand(CommandKind.Timer, "start", Text: null, Detail: Name(name));

        static VoiceCommand Start(TimeSpan length, string? name) =>
            new(CommandKind.Timer, "start", Text: ((long)Math.Round(length.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture), Detail: Name(name));
    }

    private static string? Name(string? name) => string.IsNullOrWhiteSpace(name) || name.Trim() is "new" or "the" or "my" or "a" or "it" ? null : name.Trim();

    private static VoiceCommand? Reminders(string text, string original)
    {
        if (ReminderList().IsMatch(text)) return new VoiceCommand(CommandKind.Reminder, "list");
        if (ReminderCancel().Match(text) is { Success: true } cancel)
            return new VoiceCommand(CommandKind.Reminder, cancel.Groups["all"].Success ? "cancel all" : "cancel", Text: Name(cancel.Groups["n"].Value));
        if (RemindMe().Match(original.Trim()) is not { Success: true } ask) return null;
        var (when, what) = SplitReminder(ask.Groups["rest"].Value);
        return new VoiceCommand(CommandKind.Reminder, "add", Text: what, Detail: when);
    }

    /// <summary>"at 4 to call Sam" and "to call Sam at 4": the time, and what it's about. Either can be missing.</summary>
    public static (string? When, string? What) SplitReminder(string said)
    {
        // Whether words are a time doesn't depend on the day.
        var (now, zone) = (new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.Zero), TimeZoneInfo.Utc);
        bool IsTime(string s) => SpokenTime.Moment(s, now, zone) is not null;
        said = said.Trim().TrimEnd('.', '!', '?', ' ');
        if (said.Length == 0) return (null, null);
        if (IsTime(said)) return (said, null);
        foreach (Match join in Joins().Matches(said))
            if (IsTime(said[..join.Index])) return (said[..join.Index].Trim(' ', ','), Tidy(said[(join.Index + join.Length)..]));
        foreach (Match begins in TimeBegins().Matches(said))
            if (begins.Index > 0 && IsTime(said[begins.Index..])) return (said[begins.Index..], Tidy(said[..begins.Index]));
        return (null, Tidy(said));
    }

    private static string? Tidy(string what)
    {
        what = Regex.Replace(what.Trim(' ', ',', '.'), @"^(?:to|about|that|for)\s+", "", RegexOptions.IgnoreCase).Trim();
        return what.Length == 0 ? null : what;
    }
}
