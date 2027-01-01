using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Which model carries out a skill. Auto: the local one for short, simple skills, and Claude when it can't.</summary>
public enum SkillModel { Auto, Local, Claude }

/// <summary>When a skill runs by itself: at this local time, on these days.</summary>
public sealed record SkillSchedule(IReadOnlySet<DayOfWeek> Days, TimeOnly Time)
{
    private static readonly DayOfWeek[] Week = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>"daily 07:00", "weekdays 07:00", "weekends 9:00" or "mon wed fri 18:30". Null for anything else.</summary>
    public static SkillSchedule? Parse(string text)
    {
        var parts = text.ToLowerInvariant().Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !TimeOnly.TryParseExact(parts[^1], ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        var days = new HashSet<DayOfWeek>();
        foreach (var part in parts[..^1])
            switch (part)
            {
                case "daily": days.UnionWith(Week); break;
                case "weekdays": days.UnionWith(Week[..5]); break;
                case "weekends": days.UnionWith(Week[5..]); break;
                default:
                    if (part.Length < 3 || Array.Find(Week, d => d.ToString().ToLowerInvariant().StartsWith(part, StringComparison.Ordinal)) is var day && !day.ToString().ToLowerInvariant().StartsWith(part, StringComparison.Ordinal)) return null;
                    days.Add(day);
                    break;
            }
        return new SkillSchedule(days, time);
    }

    public bool Equals(SkillSchedule? other) => other is not null && Time == other.Time && Days.SetEquals(other.Days);
    public override int GetHashCode() => HashCode.Combine(Time, Days.Count);

    public override string ToString()
    {
        var days = Days.Count == 7 ? "daily" : Days.SetEquals(Week[..5]) ? "weekdays" : Days.SetEquals(Week[5..]) ? "weekends"
            : string.Join(' ', Week.Where(Days.Contains).Select(d => d.ToString()[..3].ToLowerInvariant()));
        return $"{days} {Time.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }
}

/// <summary>Why a skill can't be used, in words for the user.</summary>
public sealed class SkillException(string message) : Exception(message);

/// <summary>A routine written down in a SKILL.md: what to say, which tools it may use, and the steps for a model.</summary>
/// <param name="Hash">SHA-256 of the whole file. An approval counts for exactly this file.</param>
public sealed record Skill(string Name, string Description, IReadOnlyList<string> Triggers, IReadOnlyList<string> Tools, SkillModel Model,
    SkillSchedule? Schedule, string Steps, string Hash, bool BuiltIn)
{
    public const int MaxFile = 16 * 1024, MaxTriggers = 10, MaxTools = 12, MaxSteps = 8000, MaxDescription = 200;
    /// <summary>In a trigger, stands for whatever the user says there: "how is {words} going".</summary>
    public const string Words = "{words}";

    private static readonly string[] Keys = ["name", "description", "triggers", "tools", "model", "schedule"];

    /// <summary>"morning-brief" as people say it.</summary>
    public string SpokenName => Name.Replace('-', ' ');

    public static bool IsName(string text) => Regex.IsMatch(text, "^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$") && text.Length <= 40;

    /// <exception cref="SkillException">Something in it isn't right.</exception>
    public static Skill Parse(byte[] file, bool builtIn)
    {
        if (file.Length > MaxFile) throw new SkillException($"The file is larger than {MaxFile / 1024} KB.");
        string text;
        try { text = new UTF8Encoding(false, true).GetString(file).TrimStart('\uFEFF').Replace("\r\n", "\n"); }
        catch (DecoderFallbackException) { throw new SkillException("The file isn't plain text."); }
        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\t'))) throw new SkillException("The file isn't plain text.");

        var lines = text.Split('\n');
        int end = lines[0].Trim() == "---" ? Array.FindIndex(lines, 1, l => l.Trim() == "---") : -1;
        if (end < 0) throw new SkillException("It must begin with settings between two lines of ---.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines[1..end])
        {
            if (line.Trim().Length == 0) continue;
            int colon = line.IndexOf(':');
            var key = colon < 0 ? "" : line[..colon];
            if (!Keys.Contains(key)) throw new SkillException($"I don't know the setting “{Short(colon < 0 ? line : key)}”.");
            if (!values.TryAdd(key, line[(colon + 1)..].Trim())) throw new SkillException($"“{key}” is there twice.");
        }

        string Need(string key) => values.TryGetValue(key, out var v) && v.Length > 0 ? v : throw new SkillException($"“{key}” is missing.");
        var name = Unquote(Need("name"));
        if (!IsName(name)) throw new SkillException("The name may only have small letters, digits and single hyphens.");
        var description = Unquote(Need("description"));
        if (description.Length > MaxDescription) throw new SkillException($"The description is longer than {MaxDescription} characters.");

        var triggers = List(Need("triggers"), "triggers");
        if (triggers.Count is 0 or > MaxTriggers) throw new SkillException($"It needs 1 to {MaxTriggers} triggers.");
        foreach (var trigger in triggers)
        {
            var plain = TextNormalizer.Normalize(trigger.Replace(Words, " "));
            if (trigger.Length > 80 || plain.Length < 4 || !plain.Contains(' ')) throw new SkillException($"The trigger “{Short(trigger)}” must have at least two words, and at most 80 characters.");
            if (trigger.Split(Words).Length > 2 || trigger.Replace(Words, "").AsSpan().IndexOfAny('{', '}') >= 0) throw new SkillException($"The trigger “{Short(trigger)}” may have {Words} once.");
        }
        var tools = values.TryGetValue("tools", out var t) && t.Length > 0 ? List(t, "tools") : [];
        if (tools.Count > MaxTools) throw new SkillException($"It may use at most {MaxTools} tools.");
        foreach (var tool in tools) if (ToolRegistry.Find(tool) is null) throw new SkillException($"There is no tool called “{Short(tool)}”.");

        var model = values.GetValueOrDefault("model", "auto") switch
        {
            "auto" or "" => SkillModel.Auto,
            "local" => SkillModel.Local,
            "claude" => SkillModel.Claude,
            _ => throw new SkillException("“model” must be auto, local or claude."),
        };
        var when = Unquote(values.GetValueOrDefault("schedule", "none"));
        var schedule = when is "none" or "" ? null : SkillSchedule.Parse(when) ?? throw new SkillException("“schedule” must be none, or like: weekdays 07:00.");

        var steps = string.Join('\n', lines[(end + 1)..]).Trim();
        if (steps.Length is 0 or > MaxSteps) throw new SkillException(steps.Length == 0 ? "It has no steps." : $"The steps are longer than {MaxSteps} characters.");
        return new Skill(name, description, triggers, [.. tools.Distinct()], model, schedule, steps, Convert.ToHexStringLower(SHA256.HashData(file)), builtIn);
    }

    /// <summary>The file for a skill with these parts.</summary>
    public static string Write(string name, string description, IEnumerable<string> triggers, IEnumerable<string> tools, string steps)
    {
        static string Line(string s) => string.Join(' ', s.Replace('"', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return $"---\nname: {Line(name)}\ndescription: {Line(description)}\ntriggers: [{string.Join(", ", triggers.Select(t => $"\"{Line(t)}\""))}]\n" +
            $"tools: [{string.Join(", ", tools.Select(Line))}]\nmodel: auto\nschedule: none\n---\n\n{steps.Replace("\r\n", "\n").Trim()}\n";
    }

    /// <summary>What the owner has to see before it may run.</summary>
    public string ForApproval() =>
        $"{Description}\n\nSay: {string.Join(" or ", Triggers.Select(t => $"“{t}”"))}\n" +
        $"May use: {(Tools.Count == 0 ? "no tools" : string.Join("; ", Tools.Select(t => $"{t} ({ToolRegistry.Find(t)!.Description.TrimEnd('.')})")))}\n" +
        (Schedule is null ? "" : $"Wants to run by itself: {Schedule}\n") + $"\nSteps:\n{Steps}";

    /// <summary>What was said where the trigger has {words}: "" when it has none, null when it isn't this trigger.</summary>
    public static string? Match(string trigger, string said)
    {
        var parts = trigger.Split(Words).Select(TextNormalizer.Normalize).ToArray();
        var text = TextNormalizer.Normalize(said);
        if (parts.Length == 1) return text == parts[0] ? "" : null;
        var (before, after) = (parts[0].Length == 0 ? "" : parts[0] + " ", parts[1].Length == 0 ? "" : " " + parts[1]);
        if (text.Length <= before.Length + after.Length || !text.StartsWith(before, StringComparison.Ordinal) || !text.EndsWith(after, StringComparison.Ordinal)) return null;
        return text[before.Length..^after.Length].Trim() is { Length: > 0 } words ? words : null;
    }

    private static string Short(string s) => s.Trim() is { Length: > 40 } l ? l[..39] + "…" : s.Trim();
    private static string Unquote(string s) => s.Length >= 2 && s[0] == s[^1] && s[0] is '"' or '\'' ? s[1..^1].Trim() : s;

    /// <summary>[one, "two, with a comma", three]</summary>
    private static List<string> List(string text, string key)
    {
        var no = new SkillException($"“{key}” must be a list like [\"one\", \"two\"] on one line.");
        if (text.Length < 2 || text[0] != '[' || text[^1] != ']') throw no;
        var inside = text[1..^1].Trim();
        if (inside.Length == 0) return [];
        var items = Regex.Matches(inside, """\G\s*(?:"(?<v>[^"]*)"|'(?<v>[^']*)'|(?<v>[^,"'\[\]]+?))\s*(?:,|$)""").Where(m => m.Length > 0).ToList();
        if (items.Count == 0 || items[^1].Index + items[^1].Length != inside.Length || inside[^1] == ',' || items.Any(i => string.IsNullOrWhiteSpace(i.Groups["v"].Value))) throw no;
        return [.. items.Select(i => i.Groups["v"].Value.Trim())];
    }
}

/// <summary>A skill, or a trigger, that can't be used, and why.</summary>
public sealed record SkillProblem(string Skill, string Message);

/// <summary>The skills there are: the ones that come with VoiceDash, and the user's own. One broken file doesn't stop the others.</summary>
public sealed class SkillLibrary
{
    public const string FileName = "SKILL.md";
    public const int MaxSkills = 60;

    public IReadOnlyList<Skill> Skills { get; private init; } = [];
    public IReadOnlyList<SkillProblem> Problems { get; private init; } = [];
    /// <summary>A file, or the folder, couldn't be read. Another program may only have had it open just then.</summary>
    public bool Unread { get; private init; }
    private HashSet<(string Skill, string Trigger)> _off = [];

    /// <summary>The ones in the program itself.</summary>
    public static IEnumerable<(string Name, byte[] File)> BuiltIn()
    {
        var program = typeof(SkillLibrary).Assembly;
        foreach (var resource in program.GetManifestResourceNames().Where(n => n.StartsWith("skill:", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = program.GetManifestResourceStream(resource)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            yield return (resource["skill:".Length..], copy.ToArray());
        }
    }

    /// <param name="folder">The user's own skills: a folder for each, with a SKILL.md in it.</param>
    /// <param name="taken">Why a trigger can't be used because VoiceDash has a meaning for it already, or null.</param>
    public static SkillLibrary Load(string folder, Func<string, string?> taken, IEnumerable<(string Name, byte[] File)>? builtIn = null)
    {
        var (skills, problems, unread) = (new List<Skill>(), new List<SkillProblem>(), false);
        void Add(string name, Func<byte[]> read, bool own)
        {
            try
            {
                var skill = Skill.Parse(read(), builtIn: !own);
                if (skill.Name != name) throw new SkillException($"Its name must be the same as its folder's, “{name}”.");
                if (skills.Any(s => s.Name == name)) throw new SkillException("There is a built-in skill with this name.");
                skills.Add(skill);
            }
            catch (SkillException ex) { problems.Add(new(name, ex.Message)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unread = true; problems.Add(new(name, "I can't read it.")); }
        }

        foreach (var (name, file) in builtIn ?? BuiltIn()) Add(name, () => file, own: false);
        string[] own = [];
        try { if (Directory.Exists(folder)) own = Directory.GetDirectories(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unread = true; problems.Add(new("", "I can't read the skills folder.")); }
        foreach (var path in own.Order(StringComparer.OrdinalIgnoreCase).Take(MaxSkills)) Add(Path.GetFileName(path), () => Read(path), own: true);
        if (own.Length > MaxSkills) problems.Add(new("", $"There are more than {MaxSkills} skills, so I left some out."));

        // A phrase that already means something keeps that meaning.
        var off = new HashSet<(string, string)>();
        for (int i = 0; i < skills.Count; i++)
            foreach (var trigger in skills[i].Triggers)
            {
                var why = taken(trigger.Replace(Skill.Words, "something")) ?? skills.Take(i).FirstOrDefault(s => s.Triggers.Any(t => Clash(t, trigger)))?.Name;
                if (why is null) continue;
                off.Add((skills[i].Name, trigger));
                problems.Add(new(skills[i].Name, $"The trigger “{trigger}” is already used by {why}, so it doesn't start this skill."));
            }
        return new SkillLibrary { Skills = skills, Problems = problems, Unread = unread, _off = off };
    }

    private static bool Clash(string a, string b) =>
        Skill.Match(a, b.Replace(Skill.Words, "something")) is not null || Skill.Match(b, a.Replace(Skill.Words, "something")) is not null;

    /// <summary>Only a real file in a real folder: a link could lead anywhere.</summary>
    private static byte[] Read(string folder)
    {
        var file = new FileInfo(Path.Combine(folder, FileName));
        if (!file.Exists) throw new SkillException($"There is no {FileName} in it.");
        if (new DirectoryInfo(folder).LinkTarget is not null || file.LinkTarget is not null) throw new SkillException("It's a link to another place, so I don't use it.");
        if (file.Length > Skill.MaxFile) throw new SkillException($"The file is larger than {Skill.MaxFile / 1024} KB.");
        return File.ReadAllBytes(file.FullName);
    }

    public bool Works(Skill skill, string trigger) => !_off.Contains((skill.Name, trigger));

    /// <summary>The skill these words start, with what was said for {words}.</summary>
    public (Skill Skill, string Words)? Find(string said)
    {
        foreach (var skill in Skills)
            foreach (var trigger in skill.Triggers)
                if (Works(skill, trigger) && Skill.Match(trigger, said) is { } words) return (skill, words);
        return null;
    }

    /// <summary>"standup", "the morning brief"</summary>
    public Skill? Named(string spoken)
    {
        var name = Regex.Replace(TextNormalizer.Normalize(spoken), "^(?:the|my|a) ", "").Replace(" ", "");
        return Skills.FirstOrDefault(s => s.Name.Replace("-", "") == name);
    }

    /// <summary>Saves a new skill in a folder of its own. Never over one that's there.</summary>
    /// <param name="rules">The ones in force by now.</param>
    public static void Save(Permit permit, PolicyRules rules, string folder, Skill skill, byte[] file)
    {
        permit.Check(PolicyAction.MakeSkill, rules);
        if (!Skill.IsName(skill.Name)) throw new SkillException("That name can't be used.");
        var own = Path.Combine(folder, skill.Name);
        if (Directory.Exists(own)) throw new SkillException($"There is already a skill called {skill.SpokenName}.");
        Directory.CreateDirectory(own);
        using var stream = new FileStream(Path.Combine(own, FileName), FileMode.CreateNew);
        stream.Write(file);
    }
}
