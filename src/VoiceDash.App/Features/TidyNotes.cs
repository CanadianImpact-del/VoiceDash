using System.IO;
using System.Text.Json.Nodes;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Tidy my notes": a model sorts them. Code copies their words into the topics, and nothing changes before a click.</summary>
/// <param name="beginLocal">A conversation of its own with the model on this PC.</param>
internal sealed class TidyNotes(Notebook notebook, ILocalServer local, Func<ISkillTalk> beginLocal, IFeatureHost host, Thinking thinking, StopSwitch stop, Questions questions, Speaking speaking)
{
    private static readonly JsonObject Schema = (JsonObject)JsonNode.Parse("""
        {"type":"object","properties":{"topics":{"type":"array","maxItems":20,"items":{"type":"object","properties":{"title":{"type":"string","maxLength":40},"notes":{"type":"array","maxItems":80,"items":{"type":"integer"}}},
        "required":["title","notes"],"additionalProperties":false}},"conflicts":{"type":"array","maxItems":10,"items":{"type":"array","minItems":2,"maxItems":2,"items":{"type":"integer"}}}},"required":["topics","conflicts"],"additionalProperties":false}
        """)!;

    public async Task<bool> RunAsync()
    {
        bool mayLocal = local.Enabled && Policies.Current.LocalModel;
        if (mayLocal && !local.Ready) local.BeginLoading();
        bool useLocal = mayLocal && local.Ready, claude = host.ClaudeReady && !notebook.KeepHere;
        if (!useLocal && !claude) { speaking.Reply(mayLocal ? "The local model is still loading. Try again in a moment." : notebook.KeepHere ? "Your notes stay on this PC, so tidying them needs the local model." : "Tidying notes needs Claude or the local model, and neither is set up."); return false; }
        var (folder, pressed) = (notebook.Folder, stop.Token);
        var (notes, sorted, topics) = await stop.UnlessPressed(Task.Run(() =>
        {
            var wiki = folder.Files("wiki").Select(f => (f.File, Text: folder.Read(f.File) ?? "")).ToList();
            var done = wiki.SelectMany(w => MemoryFolder.Links(w.Text)).ToHashSet();
            var names = wiki.Where(w => MemoryFolder.Links(w.Text).Any()).Select(w => Path.GetFileNameWithoutExtension(w.File)).ToList();
            // Claude gets a few at a time, never the whole folder.
            var chosen = WikiTidy.Choose(folder.Notes().Where(n => !Privacy.Filter.Clean(n.Text).Found), done, useLocal ? WikiTidy.MostNotes : 20, useLocal ? WikiTidy.MostCharacters : 3000);
            return (chosen, done, names);
        }));
        if (notes.All(n => sorted.Contains(n.Id))) { speaking.Reply(notes.Count == 0 ? "There are no notes to tidy yet." : "Your notes are tidy already."); return true; }

        using var job = thinking.Begin();
        thinking.Show();
        IReadOnlyList<WikiChange> changes;
        try
        {
            using ISkillTalk talk = useLocal ? beginLocal() : host.BeginClaude(longReply: false);
            var reply = await talk.NextAsync(WikiTidy.SystemPrompt, [new SkillLine(false, WikiTidy.Question(notes, sorted, topics))], (JsonObject)Schema.DeepClone(), job.Token);
            changes = await Task.Run(() => WikiTidy.Plan(folder, WikiTidy.Read(reply, notes, sorted, topics)));
            job.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { return false; }
        catch (FormatException) { speaking.Reply("I couldn't sort them this time. Try again later."); return false; }
        catch (ClaudeCodeException ex) { speaking.Reply(ex.Message); return false; }
        catch (Exception ex) when (ex is not MemoryException) { AppPaths.LogError("Tidying notes", ex); speaking.Reply("I couldn't sort them this time. Try again later."); return false; }
        finally
        {
            thinking.End(job);
            thinking.Hide();
        }
        if (changes.Count == 0) { speaking.Reply("Your notes are tidy already."); return true; }
        if (await questions.ApproveAsync(PolicyAction.ChangeMemory, $"Tidy your notes like this? {(useLocal ? "The local model" : "Claude")} sorted them; the words are yours.\n\n{string.Join("\n\n", changes.Select(c => c.Diff))}", "Okay, I left them as they are.") is null) return false;
        var problems = new List<string>();
        await Task.Run(() => { foreach (var change in changes) try { folder.Apply(change); } catch (MemoryException ex) { problems.Add(ex.Message); } });
        speaking.Reply(problems.Count == 0 ? "Done. The earlier versions are kept." : string.Join(" ", problems), pressed);
        _ = notebook.RefreshAsync();
        return problems.Count == 0;
    }
}
