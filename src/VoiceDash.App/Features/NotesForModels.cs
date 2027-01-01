using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>What models get to see of the owner's notes: a few that fit a question. The owner is shown which.</summary>
internal sealed class NotesForModels(Notebook notebook, ILocalServer local, LocalRouter router, WhoAsks who, Thinking thinking, Questions questions, Speaking speaking, TimeProvider clock)
{
    private static readonly HashSet<string> QuestionWords = ["what", "what's", "when", "when's", "where", "where's", "who", "who's", "which", "how", "is", "are", "am", "do", "does", "did", "can", "should", "was", "were", "have", "has"];

    public async Task<IReadOnlyList<MemoryNote>> ForAsync(string question)
    {
        if (!Directory.Exists(notebook.Root) || !WhoAsks.May(PolicyAction.ReadMemory, who.Owner)) return [];
        try { return await thinking.SearchAsync(() => notebook.Memory.ForQuestionAsync(question, Privacy.Filter)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Memory", ex); return []; }
    }

    /// <summary>The same, unless the notes have to stay on this PC.</summary>
    public async Task<IReadOnlyList<MemoryNote>> ForClaudeAsync(string question) => notebook.KeepHere ? [] : await ForAsync(question);

    public void ShowUsed(IReadOnlyList<MemoryNote> notes, string how) =>
        speaking.Show($"{how}: {string.Join("; ", notes.Select(n => $"“{n.Text}” ({n.At.ToLocalTime():d MMM})"))}");

    /// <summary>The local model's answer from the owner's notes, when they have it.</summary>
    public async Task<string?> AnswerAsync(string phrase, CancellationToken ct)
    {
        if (!local.Ready || !QuestionWords.Contains(TextNormalizer.Normalize(phrase).Split(' ')[0])) return null;
        var notes = await ForAsync(phrase);
        ct.ThrowIfCancellationRequested();
        if (notes.Count == 0) return null;
        thinking.Show(local: true);
        var answer = await router.AnswerFromNotesAsync(phrase, notes, ct);
        if (answer is not null) ShowUsed(notes, "From your notes, on this PC");
        return answer;
    }

    // ---------- for skills ----------

    public async Task<SkillToolResult> FindAsync(string about)
    {
        var found = await notebook.Memory.SearchAsync(about);
        var notes = found.Notes.Where(n => !Privacy.Filter.Clean(n.Text).Found).Take(Memory.MostExcerpts).ToList();
        if (notes.Count > 0) ShowUsed(notes, "A skill read");
        // A page's title can be in there, so all of it counts as written by others.
        return Facts.Given(Fact.List<Excerpt>([.. notes.Select(n => new Excerpt(n.At.ToString("yyyy-MM-dd", null), n.IsOwners ? "the owner's own words" : n.Where, n.Text))]));
    }

    private sealed record Excerpt(string Day, string Source, string Text);

    /// <summary>A skill can't save anything. It can ask whether to keep what the owner answered, and only a click does it.</summary>
    public async Task<SkillToolResult> OfferAsync(Ruling ruling, IReadOnlyList<(string Question, string Answer)> answers, string about, CancellationToken ct)
    {
        if (answers.Count == 0) return new("The owner hasn't told you anything to keep.", Ok: false);
        about = string.Join(' ', TextNormalizer.Normalize(about).Split(' ').Take(8));
        List<string> notes = about == "everything" ? [.. answers.Select(a => $"{a.Question} {a.Answer}")]
            : [$"{(about.Length > 0 ? $"{Wording.Capitalize(about)}: " : "")}{answers[^1].Answer}"];
        var text = string.Join("\n\n", notes);
        if (Privacy.Filter.Clean(text).Found) { speaking.Reply(Notebook.SecretInNote); return new("It had a secret in it, so it wasn't saved.", Ok: false); }
        var waiting = System.Diagnostics.Stopwatch.StartNew();
        var answer = await questions.ApproveAsync(PolicyAction.ChangeMemory, $"Remember this?\n\n{text}", noReply: null).WaitAsync(ct);
        thinking.Show();
        if (answer is not { } yes) return new("The owner said no.", Ok: false, Waited: waiting.Elapsed);
        var permit = ruling.With(yes);
        try { foreach (var note in notes) notebook.LastSaved = await Task.Run(() => notebook.Folder.Save(permit.Again(), Policies.Current, note, NoteSource.Owner, "", clock.GetLocalNow()), ct); }
        catch (MemoryException ex) { return new(ex.Message, Ok: false, Waited: waiting.Elapsed); }
        _ = notebook.RefreshAsync();
        return new("Saved.", Waited: waiting.Elapsed);
    }
}
