using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>A note on the Memory page.</summary>
public sealed record MemoryRow(MemoryNote Note)
{
    public string Text => Note.Text;
    public string When => $"{Note.At.ToLocalTime():ddd d MMM yyyy, h:mm tt}{(Note.IsOwners ? "" : $" · {Note.Where}")}";
}

/// <summary>Memory: what the owner asked to be remembered, in plain Markdown files.</summary>
public sealed partial class CommandCenter
{
    private Memory _memory;
    private MemoryNote? _lastSaved; // for "undo that"

    private string MemoryPath => string.IsNullOrWhiteSpace(_settings.MemoryFolder) ? Path.Combine(AppPaths.Folder, "memory") : _settings.MemoryFolder;
    public string MemoryRoot => _memory.Folder.Root;
    public ObservableCollection<MemoryRow> MemoryRows { get; } = [];
    public string MemoryNotice { get; private set; } = "";
    public bool KeepMemoryHere { get => _settings.KeepMemoryHere; set { _settings.KeepMemoryHere = value; _settings.Save(); Raise(nameof(KeepMemoryHere)); } }

    /// <summary>Uses another folder from now on. What's in the old one stays there.</summary>
    public void ChooseMemoryFolder(string folder)
    {
        _settings.MemoryFolder = folder;
        _settings.Save();
        _memory = new Memory(_database, new MemoryFolder(folder));
        _lastSaved = null;
        Raise(nameof(MemoryRoot));
        _ = RefreshMemoryAsync();
    }

    /// <summary>The owner's own click in VoiceDash's window, whatever is being said meanwhile.</summary>
    private Asker AtTheScreen => new(CommandSource.Typed, Rules, FollowUp: false, Unattended: false, Untrusted: false, _stop.Token);

    /// <summary>Only reached by the owner's own words: voice with the wake word, or typed. A model has no way here.</summary>
    private async Task<bool> MemoryCommandAsync(VoiceCommand command, string text)
    {
        try
        {
            switch (command.Target)
            {
                case "save": return await RememberAsync(command.Text!, NoteSource.Owner, "");
                case "page": return await RememberPageAsync();
                case "recall" or "search": await RecallAsync(command.Text!, text, orAsk: command.Target == "recall"); return true;
                case "forget": return await ForgetAsync(command.Text!);
                case "tidy": return await TidyAsync();
                default: return await UndoAsync();
            }
        }
        catch (MemoryException ex) { if (ex.InnerException is { } why) AppPaths.LogError("Memory", why); Reply(ex.Message); return false; }
    }

    private const string SecretInNote = "That sounded like it has a password, key, code or card number in it, so I didn't save it. A password manager is the place for those.";

    private async Task<bool> RememberAsync(string what, NoteSource source, string from)
    {
        if (Privacy.Filter.Clean(what).Found) { Reply(SecretInNote); return false; }
        var (folder, stop) = (_memory.Folder, _stop.Token);
        if (await _stop.UnlessPressed(Task.Run(() => folder.Notes().Any(n => n.Source == source && TextNormalizer.Normalize(n.Text) == TextNormalizer.Normalize(what))))) { Reply("I have that already."); return true; }
        _lastSaved = await Task.Run(() => folder.Save(what, source, from, Now));
        Reply($"I'll remember: “{_lastSaved.Text}”. If that's not right, say “{WakeDisplay}undo that”.", stop);
        _ = RefreshMemoryAsync();
        return true;
    }

    /// <summary>The page's title and address. They're the site's words, not the owner's.</summary>
    private async Task<bool> RememberPageAsync()
    {
        if (await _stop.UnlessPressed(Task.Run(() => _desktop.CurrentPage(null))) is not { Address: { Scheme: "http" or "https" } address } page) { Reply("I don't see a website in your browser."); return false; }
        if (PageRules.IsBlocked(address, Rules.BlockedSites)) { Reply("That site is on your list of blocked sites, so I left it alone."); return false; }
        return await RememberAsync(page.Title, NoteSource.WebPage, address.GetLeftPart(UriPartial.Path));
    }

    private async Task<bool> UndoAsync()
    {
        if (_lastSaved is not { } note) { Reply("There's nothing I can undo."); return false; }
        _lastSaved = null;
        var (folder, stop) = (_memory.Folder, _stop.Token);
        var problems = await Task.Run(() => folder.Forget(folder.PlanForget([note])));
        await _memory.SyncAsync();
        Reply(problems.Count == 0 ? "Okay, I've dropped that note." : string.Join(" ", problems), stop);
        _ = RefreshMemoryAsync();
        return problems.Count == 0;
    }

    /// <summary>Says what's in memory, word for word. No model is needed for that, and none gets to see it.</summary>
    private async Task RecallAsync(string about, string text, bool orAsk)
    {
        var found = await _stop.UnlessPressed(_memory.SearchAsync(about, all: orAsk));
        if (found.Notes.Count == 0 && found.Files.Count == 0)
        {
            // "What do you know about black holes" isn't about memory.
            if (orAsk) Ask(_parser.WithoutWakeWord(text), text);
            else Reply($"I have no notes about {about}.");
            return;
        }
        var said = found.Notes.Take(3).Select(n => n.IsOwners ? $"{SayDay(n.At)} you told me: “{n.Text}”." : $"{n.Said}.").ToList();
        if (found.Notes.Count > 3) said.Add($"There are {found.Notes.Count - 3} more on the Memory page.");
        if (found.Notes.Count == 0) said.Add($"You wrote about that yourself, in {string.Join(" and ", found.Files.Take(3).Select(f => Path.GetFileNameWithoutExtension(f)))}.");
        Reply(string.Join(" ", said));
        MemoryRows.Clear();
        foreach (var n in found.Notes.Take(200)) MemoryRows.Add(new(n));
    }

    private string SayDay(DateTimeOffset at)
    {
        var (day, today) = (at.LocalDateTime.Date, Now.LocalDateTime.Date);
        return day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday" : day.Year == today.Year ? $"On {day:MMMM d}" : $"On {day:MMMM d, yyyy}";
    }

    private async Task<bool> ForgetAsync(string about)
    {
        var found = await _stop.UnlessPressed(_memory.SearchAsync(about, all: true));
        if (found.Notes.Count == 0)
        {
            Reply(found.Files.Count == 0 ? $"I have no notes about {about}." : $"Only what you wrote yourself in {string.Join(" and ", found.Files.Take(3))} mentions that, so change it there.");
            return false;
        }
        if (found.Notes.Count > 20) { Reply($"That fits {found.Notes.Count} notes. Say it more exactly, or delete them on the Memory page."); return false; }
        return await ForgetAsync(found.Notes, found.Files);
    }

    /// <summary>Shows everything that will go, and deletes it after a click.</summary>
    public async Task<bool> ForgetAsync(IReadOnlyList<MemoryNote> notes, IReadOnlyList<string>? alsoIn = null)
    {
        if (ActionPolicy.Decide(new PolicyRequest(PolicyAction.ChangeMemory, AtTheScreen)) is { Decision: PolicyDecision.Block } blocked) { Reply(blocked.Reason); return false; }
        var (folder, stop) = (_memory.Folder, _stop.Token);
        var plan = await _stop.UnlessPressed(Task.Run(() => folder.PlanForget(notes, alsoIn)));
        var card = $"Forget this for good?\n\n{string.Join('\n', plan.Notes.Select(n => $"{n.At.ToLocalTime():d MMM yyyy}  {n.Said}"))}" +
            (plan.Changes.Count > 0 ? "\n\nAnd where it's mentioned:\n" + string.Join("\n", plan.Changes.Select(c => c.Diff)) : "") +
            (plan.AlsoIn.Count > 0 ? $"\n\nWhat you wrote yourself stays: {string.Join(", ", plan.AlsoIn)}" : "");
        if (await _questions.ApproveAsync(PolicyAction.ChangeMemory, card, "Okay, I kept it.") is null) return false;
        var problems = await Task.Run(() => folder.Forget(plan));
        if (_lastSaved is { } last && plan.Notes.Any(n => n.Id == last.Id)) _lastSaved = null;
        await _memory.SyncAsync();
        Reply(problems.Count == 0 ? "Forgotten." : string.Join(" ", problems) + " Try again in a moment.", stop);
        _ = RefreshMemoryAsync();
        return problems.Count == 0;
    }

    private static readonly JsonObject TidySchema = (JsonObject)JsonNode.Parse("""
        {"type":"object","properties":{"topics":{"type":"array","maxItems":20,"items":{"type":"object","properties":{"title":{"type":"string","maxLength":40},"notes":{"type":"array","maxItems":80,"items":{"type":"integer"}}},
        "required":["title","notes"],"additionalProperties":false}},"conflicts":{"type":"array","maxItems":10,"items":{"type":"array","minItems":2,"maxItems":2,"items":{"type":"integer"}}}},"required":["topics","conflicts"],"additionalProperties":false}
        """)!;

    /// <summary>A model sorts the notes; code copies their words into the topics, and nothing changes before a click.</summary>
    public async Task<bool> TidyAsync()
    {
        bool local = _local.Enabled && Rules.LocalModel;
        if (local && !_local.Ready) _local.BeginLoading();
        bool useLocal = local && _local.Ready, claude = Rules.Claude && ClaudeConfigured && !_settings.KeepMemoryHere;
        if (!useLocal && !claude) { Reply(local ? "The local model is still loading. Try again in a moment." : _settings.KeepMemoryHere ? "Your notes stay on this PC, so tidying them needs the local model." : "Tidying notes needs Claude or the local model, and neither is set up."); return false; }
        var (folder, quiet) = (_memory.Folder, _stop.Token);
        var (notes, sorted, topics) = await _stop.UnlessPressed(Task.Run(() =>
        {
            var wiki = folder.Files("wiki").Select(f => (f.File, Text: folder.Read(f.File) ?? "")).ToList();
            var done = wiki.SelectMany(w => MemoryFolder.Links(w.Text)).ToHashSet();
            var names = wiki.Where(w => MemoryFolder.Links(w.Text).Any()).Select(w => Path.GetFileNameWithoutExtension(w.File)).ToList();
            // Claude gets a few at a time, never the whole folder.
            var chosen = WikiTidy.Choose(folder.Notes().Where(n => !Privacy.Filter.Clean(n.Text).Found), done, useLocal ? WikiTidy.MostNotes : 20, useLocal ? WikiTidy.MostCharacters : 3000);
            return (chosen, done, names);
        }));
        if (notes.All(n => sorted.Contains(n.Id))) { Reply(notes.Count == 0 ? "There are no notes to tidy yet." : "Your notes are tidy already."); return true; }

        _claudeCts?.Cancel();
        using var stop = _claudeCts = new CancellationTokenSource();
        State = MicState.Thinking;
        IReadOnlyList<WikiChange> changes;
        try
        {
            using ISkillTalk talk = useLocal ? new LocalSkillTalk(_local) : BeginClaude();
            var reply = await talk.NextAsync(WikiTidy.SystemPrompt, [new SkillLine(false, WikiTidy.Question(notes, sorted, topics))], (JsonObject)TidySchema.DeepClone(), stop.Token);
            changes = await Task.Run(() => WikiTidy.Plan(folder, WikiTidy.Read(reply, notes, sorted, topics)));
            stop.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return false; }
        catch (FormatException) { Reply("I couldn't sort them this time. Try again later."); return false; }
        catch (ClaudeCodeException ex) { Reply(ex.Message); return false; }
        catch (Exception ex) when (ex is not MemoryException) { AppPaths.LogError("Tidying notes", ex); Reply("I couldn't sort them this time. Try again later."); return false; }
        finally
        {
            if (ReferenceEquals(_claudeCts, stop)) _claudeCts = null;
            if (State == MicState.Thinking) State = Resting;
        }
        if (changes.Count == 0) { Reply("Your notes are tidy already."); return true; }
        if (await _questions.ApproveAsync(PolicyAction.ChangeMemory, $"Tidy your notes like this? {(useLocal ? "The local model" : "Claude")} sorted them; the words are yours.\n\n{string.Join("\n\n", changes.Select(c => c.Diff))}", "Okay, I left them as they are.") is null) return false;
        var problems = new List<string>();
        await Task.Run(() => { foreach (var change in changes) try { folder.Apply(change); } catch (MemoryException ex) { problems.Add(ex.Message); } });
        Reply(problems.Count == 0 ? "Done. The earlier versions are kept." : string.Join(" ", problems), quiet);
        _ = RefreshMemoryAsync();
        return problems.Count == 0;
    }

    // ---------- for questions and skills ----------

    private async Task<IReadOnlyList<MemoryNote>> NotesForAsync(string question)
    {
        if (!Directory.Exists(_memory.Folder.Root) || !MayRead(PolicyAction.ReadMemory, By(CommandSource.Voice, _stop.Token))) return [];
        try { return await LookBackAsync(() => _memory.ForQuestionAsync(question, Privacy.Filter)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Memory", ex); return []; }
    }

    private void ShowUsed(IReadOnlyList<MemoryNote> notes, string how) =>
        Show($"{how}: {string.Join("; ", notes.Select(n => $"“{n.Text}” ({n.At.ToLocalTime():d MMM})"))}");

    private static readonly HashSet<string> QuestionWords = ["what", "what's", "when", "when's", "where", "where's", "who", "who's", "which", "how", "is", "are", "am", "do", "does", "did", "can", "should", "was", "were", "have", "has"];

    /// <summary>The local model's answer from the owner's notes, when they have it.</summary>
    private async Task<string?> AnswerFromMemoryAsync(string phrase, CancellationToken ct)
    {
        if (!_local.Ready || !QuestionWords.Contains(TextNormalizer.Normalize(phrase).Split(' ')[0])) return null;
        var notes = await NotesForAsync(phrase);
        ct.ThrowIfCancellationRequested();
        if (notes.Count == 0) return null;
        _askingLocal = true;
        State = MicState.Thinking;
        Raise(nameof(StatusText));
        var answer = await _router.AnswerFromNotesAsync(phrase, notes, ct);
        if (answer is not null) ShowUsed(notes, "From your notes, on this PC");
        return answer;
    }

    private async Task<SkillToolResult> MemoryFactAsync(string about)
    {
        var found = await _memory.SearchAsync(about);
        var notes = found.Notes.Where(n => !Privacy.Filter.Clean(n.Text).Found).Take(Memory.MostExcerpts).ToList();
        if (notes.Count > 0) ShowUsed(notes, "A skill read");
        // A page's title can be in there, so all of it counts as written by others.
        return Given(Fact.List<MemoryExcerpt>([.. notes.Select(n => new MemoryExcerpt(n.At.ToString("yyyy-MM-dd", null), n.IsOwners ? "the owner's own words" : n.Where, n.Text))]));
    }

    private sealed record MemoryExcerpt(string Day, string Source, string Text);

    /// <summary>A skill can't save anything. It can ask whether to keep what the owner answered, and only a click does it.</summary>
    private async Task<SkillToolResult> OfferNoteAsync(SkillRun run, string about, CancellationToken ct)
    {
        if (run.Answers.Count == 0) return new("The owner hasn't told you anything to keep.", Ok: false);
        about = string.Join(' ', TextNormalizer.Normalize(about).Split(' ').Take(8));
        List<string> notes = about == "everything" ? [.. run.Answers.Select(a => $"{a.Question} {a.Answer}")]
            : [$"{(about.Length > 0 ? $"{Wording.Capitalize(about)}: " : "")}{run.Answers[^1].Answer}"];
        var text = string.Join("\n\n", notes);
        if (Privacy.Filter.Clean(text).Found) { Reply(SecretInNote); return new("It had a secret in it, so it wasn't saved.", Ok: false); }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool yes = await _questions.ApproveAsync(PolicyAction.ChangeMemory, $"Remember this?\n\n{text}", noReply: null).WaitAsync(ct) is not null;
        State = MicState.Thinking;
        if (!yes) return new("The owner said no.", Ok: false, Waited: clock.Elapsed);
        try { foreach (var note in notes) _lastSaved = await Task.Run(() => _memory.Folder.Save(note, NoteSource.Owner, "", Now), ct); }
        catch (MemoryException ex) { return new(ex.Message, Ok: false, Waited: clock.Elapsed); }
        _ = RefreshMemoryAsync();
        return new("Saved.", Waited: clock.Elapsed);
    }

    // ---------- the page ----------

    public async Task RefreshMemoryAsync(string about = "")
    {
        try
        {
            var folder = _memory.Folder;
            var notes = about.Trim().Length > 0 ? (await _memory.SearchAsync(about)).Notes : await Task.Run(folder.Notes);
            MemoryRows.Clear();
            foreach (var n in notes.Take(200)) MemoryRows.Add(new(n));
            bool may = MayRead(PolicyAction.ReadMemory, AtTheScreen);
            MemoryNotice = !may ? "Memory is turned off on this PC." : notes.Count > 200 ? $"The newest 200 of {notes.Count}." : notes.Count > 0 ? "" : about.Trim().Length > 0 ? "Nothing found." : $"Nothing yet. Say “{WakeDisplay}remember that…”.";
            if (!may) MemoryRows.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Memory", ex); MemoryNotice = "The memory folder can't be read right now."; }
        Raise(nameof(MemoryNotice));
    }

    /// <summary>All notes in one zip, as they are.</summary>
    public async Task ExportMemoryAsync(string to)
    {
        var folder = _memory.Folder;
        await Task.Run(() =>
        {
            using var zip = new ZipArchive(new FileStream(to, FileMode.Create), ZipArchiveMode.Create);
            foreach (var part in new[] { "raw", "wiki", "outputs" })
                foreach (var (file, _) in folder.Files(part))
                    if (folder.Read(file) is { } text) { using var w = new StreamWriter(zip.CreateEntry("memory/" + file.Replace('\\', '/')).Open()); w.Write(text); }
        });
    }
}
