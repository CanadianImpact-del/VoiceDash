using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>A note on the Memory page.</summary>
internal sealed record MemoryRow(MemoryNote Note)
{
    public string Text => Note.Text;
    public string When => $"{Note.At.ToLocalTime():ddd d MMM yyyy, h:mm tt}{(Note.IsOwners ? "" : $" · {Note.Where}")}";
}

/// <summary>What the owner asked to be remembered, in plain Markdown files, and what the Memory page shows of it.</summary>
internal sealed class Notebook(Database database, AppSettings settings, WhoAsks who, Understanding understanding, StopSwitch stop, Questions questions, Speaking speaking) : Observable
{
    public const string SecretInNote = "That sounded like it has a password, key, code or card number in it, so I didn't save it. A password manager is the place for those.";

    public Memory Memory { get; private set; } = new(database, new MemoryFolder(string.IsNullOrWhiteSpace(settings.MemoryFolder) ? Path.Combine(AppPaths.Folder, "memory") : settings.MemoryFolder));
    public MemoryFolder Folder => Memory.Folder;
    public string Root => Folder.Root;

    /// <summary>For "undo that".</summary>
    public MemoryNote? LastSaved { get; set; }

    /// <summary>Only the model on this PC may read the notes.</summary>
    public bool KeepHere { get => settings.KeepMemoryHere; set { settings.KeepMemoryHere = value; settings.Save(); Raise(nameof(KeepHere)); } }

    /// <summary>Uses another folder from now on. What's in the old one stays there.</summary>
    public void Choose(string folder)
    {
        settings.MemoryFolder = folder;
        settings.Save();
        Memory = new Memory(database, new MemoryFolder(folder));
        LastSaved = null;
        Raise(nameof(Root));
        _ = RefreshAsync();
    }

    /// <summary>Shows everything that will go, and deletes it after a click.</summary>
    public async Task<bool> ForgetAsync(IReadOnlyList<MemoryNote> notes, IReadOnlyList<string>? alsoIn = null)
    {
        var ruling = Ruling.On(new(PolicyAction.ChangeMemory, who.AtTheScreen));
        if (ruling.Refused) { speaking.Reply(ruling.Result.Reason); return false; }
        var (folder, pressed) = (Folder, stop.Token);
        var plan = await stop.UnlessPressed(Task.Run(() => folder.PlanForget(notes, alsoIn)));
        var card = $"Forget this for good?\n\n{string.Join('\n', plan.Notes.Select(n => $"{n.At.ToLocalTime():d MMM yyyy}  {n.Said}"))}" +
            (plan.Changes.Count > 0 ? "\n\nAnd where it's mentioned:\n" + string.Join("\n", plan.Changes.Select(c => c.Diff)) : "") +
            (plan.AlsoIn.Count > 0 ? $"\n\nWhat you wrote yourself stays: {string.Join(", ", plan.AlsoIn)}" : "");
        if (await questions.ApproveAsync(PolicyAction.ChangeMemory, card, "Okay, I kept it.") is not { } yes) return false;
        var permit = ruling.With(yes);
        var problems = await Task.Run(() => folder.Forget(permit, Policies.Current, plan));
        if (LastSaved is { } last && plan.Notes.Any(n => n.Id == last.Id)) LastSaved = null;
        await Memory.SyncAsync();
        speaking.Reply(problems.Count == 0 ? "Forgotten." : string.Join(" ", problems) + " Try again in a moment.", pressed);
        _ = RefreshAsync();
        return problems.Count == 0;
    }

    // ---------- the page ----------

    public ObservableCollection<MemoryRow> Rows { get; } = [];
    public string Notice { get; private set; } = "";

    public void Show(IEnumerable<MemoryNote> notes)
    {
        Rows.Clear();
        foreach (var n in notes.Take(200)) Rows.Add(new(n));
    }

    public async Task RefreshAsync(string about = "")
    {
        try
        {
            var folder = Folder;
            var notes = about.Trim().Length > 0 ? (await Memory.SearchAsync(about)).Notes : await Task.Run(folder.Notes);
            Show(notes);
            bool may = WhoAsks.May(PolicyAction.ReadMemory, who.AtTheScreen);
            Notice = !may ? "Memory is turned off on this PC." : notes.Count > 200 ? $"The newest 200 of {notes.Count}." : notes.Count > 0 ? "" : about.Trim().Length > 0 ? "Nothing found." : $"Nothing yet. Say “{understanding.Name}remember that…”.";
            if (!may) Rows.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Memory", ex); Notice = "The memory folder can't be read right now."; }
        Raise(nameof(Notice));
    }

    /// <summary>All notes in one zip, as they are.</summary>
    public async Task ExportAsync(string to)
    {
        var folder = Folder;
        await Task.Run(() =>
        {
            using var zip = new ZipArchive(new FileStream(to, FileMode.Create), ZipArchiveMode.Create);
            foreach (var part in new[] { "raw", "wiki", "outputs" })
                foreach (var (file, _) in folder.Files(part))
                    if (folder.Read(file) is { } text) { using var w = new StreamWriter(zip.CreateEntry("memory/" + file.Replace('\\', '/')).Open()); w.Write(text); }
        });
    }
}
