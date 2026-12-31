using System.Collections.ObjectModel;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>A skill on the Skills page.</summary>
internal sealed class SkillRow(Skill skill, bool on, string status, string last, Action<bool> turn) : Observable
{
    private bool _on = on;
    public Skill Skill => skill;
    public string Name => skill.SpokenName;
    public string Kind => skill.BuiltIn ? "BUILT IN" : "YOURS";
    public string Description => skill.Description;
    public string Say { get; } = "Say: " + string.Join(" or ", skill.Triggers.Select(t => $"“{t.Replace(Skill.Words, "…")}”"));
    public string Tools { get; } = "May use: " + (skill.Tools.Count == 0 ? "no tools" : string.Join(", ", skill.Tools));
    public string Status => status;
    public string Last => last;
    public bool On { get => _on; set { if (Set(ref _on, value)) turn(value); } }
}

/// <summary>The skills there are: routines from SKILL.md files. Which ones the owner turned off or approved, and what the Skills page shows of them.</summary>
internal sealed class SkillList(AppSettings settings, AppList apps, Understanding understanding, History history)
{
    public static string Folder => Path.Combine(AppPaths.Folder, "skills");

    private SkillLibrary _library = new();
    private string _files = "?"; // what the folder looked like when it was read

    /// <summary>All of them, read again when a file has changed.</summary>
    public SkillLibrary Read()
    {
        string now;
        try
        {
            now = !Directory.Exists(Folder) ? "" : string.Join('|', Directory.GetDirectories(Folder).Take(SkillLibrary.MaxSkills + 1)
                .Select(d => new FileInfo(Path.Combine(d, SkillLibrary.FileName))).Select(f => $"{f.FullName} {(f.Exists ? $"{f.LastWriteTimeUtc.Ticks} {f.Length}" : "-")}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return _library; }
        now += "|" + string.Join('|', apps.All.SelectMany(a => a.SpokenNames())); // an app's name can take a trigger
        if (now == _files) return _library;
        _library = SkillLibrary.Load(Folder, Taken);
        _files = _library.Unread ? "?" : now; // a file that was busy is tried again next time
        return _library;
    }

    /// <summary>What these words do already, without skills. Null when they aren't a command.</summary>
    public string? Taken(string phrase)
    {
        var commands = understanding.Parser.ParseAll(phrase);
        if (commands.Count > 1) return "other commands";
        return commands[0] switch
        {
            { Kind: CommandKind.None or CommandKind.AskClaude } => null,
            // "run my standup" sounds like opening something, but there may be nothing with that name.
            { Kind: CommandKind.Launch, Target: { } app } => apps.Match(app).Status != MatchStatus.NotFound || WebSites.IsKnown(app) ? $"opening {app}" : null,
            _ => "a built-in command",
        };
    }

    /// <summary>The command for a phrase that starts a skill; built-in commands go first.</summary>
    public VoiceCommand? CommandIn(string text)
    {
        var said = understanding.WithoutName(text);
        return Read().Find(said) is not null && Taken(said) is null ? new VoiceCommand(CommandKind.Skill, "trigger", Text: said) : null;
    }

    public bool IsOff(Skill skill) => settings.SkillsOff.Contains(skill.Name);

    public void Turn(Skill skill, bool on)
    {
        settings.SkillsOff.RemoveAll(n => n == skill.Name);
        if (!on) settings.SkillsOff.Add(skill.Name);
        settings.Save();
        _ = RefreshAsync();
    }

    /// <summary>The owner has seen this file and clicked. Any change to it needs another click.</summary>
    public bool Approved(Skill skill) => settings.ApprovedSkills.GetValueOrDefault(skill.Name) == skill.Hash;

    public void Approve(Skill skill)
    {
        settings.ApprovedSkills[skill.Name] = skill.Hash;
        settings.Save();
    }

    // ---------- the page ----------

    public ObservableCollection<SkillRow> Rows { get; } = [];
    public ObservableCollection<SkillProblem> Problems { get; } = [];

    public async Task RefreshAsync()
    {
        var last = await history.LastRunsAsync();
        var library = Read();
        Rows.Clear();
        foreach (var skill in library.Skills)
        {
            var ran = last.TryGetValue(skill.Name, out var l) ? $"Last run {l.At.ToLocalTime():ddd d MMM, h:mm tt}: {l.Outcome switch { "Done" => "done", "Stopped" => "stopped", "TooLong" => "took too long", _ => "didn't work" }}" : "Hasn't run yet";
            Rows.Add(new SkillRow(skill, !IsOff(skill), skill.BuiltIn || Approved(skill) ? "" : "New or changed: it shows what it may do and asks for a click first.", ran, on => Turn(skill, on)));
        }
        Problems.Clear();
        foreach (var problem in library.Problems) Problems.Add(problem);
    }
}
