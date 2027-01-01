using System.IO;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Remember that…", "what do you know about…", "forget…". Only the owner's own words get here, spoken with the wake word or typed: a model has no way in.</summary>
internal sealed class MemoryNotes(Notebook notebook, TidyNotes tidy, IAnswering answering, Understanding understanding, IDesktop desktop, StopSwitch stop, Speaking speaking, TimeProvider clock) : IFeature
{
    public IReadOnlyList<Ability> Abilities => [new(CommandKind.Memory, RunAsync)];

    private async Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling)
    {
        try
        {
            switch (command.Target)
            {
                case "save": return await RememberAsync(ruling, command.Text!, NoteSource.Owner, "");
                case "page": return await RememberPageAsync(ruling);
                case "recall" or "search": await RecallAsync(command.Text!, phrase.Text, orAsk: command.Target == "recall"); return true;
                case "forget": return await ForgetAsync(command.Text!);
                case "tidy": return await tidy.RunAsync(ruling);
                default: return await UndoAsync(ruling);
            }
        }
        catch (MemoryException ex) { if (ex.InnerException is { } why) AppPaths.LogError("Memory", why); speaking.Reply(ex.Message); return false; }
    }

    private async Task<bool> RememberAsync(Ruling ruling, string what, NoteSource source, string from)
    {
        if (Privacy.Filter.Clean(what).Found) { speaking.Reply(Notebook.SecretInNote); return false; }
        var (folder, pressed) = (notebook.Folder, stop.Token);
        if (await stop.UnlessPressed(Task.Run(() => folder.Notes().Any(n => n.Source == source && TextNormalizer.Normalize(n.Text) == TextNormalizer.Normalize(what))))) { speaking.Reply("I have that already."); return true; }
        var saved = notebook.LastSaved = await Task.Run(() => folder.Save(ruling.Permit, Policies.Current, what, source, from, clock.GetLocalNow()));
        speaking.Reply($"I'll remember: “{saved.Text}”. If that's not right, say “{understanding.Name}undo that”.", pressed);
        _ = notebook.RefreshAsync();
        return true;
    }

    /// <summary>The page's title and address. They're the site's words, not the owner's.</summary>
    private async Task<bool> RememberPageAsync(Ruling ruling)
    {
        if (await stop.UnlessPressed(Task.Run(() => desktop.CurrentPage(null))) is not { Address: { Scheme: "http" or "https" } address } page) { speaking.Reply("I don't see a website in your browser."); return false; }
        if (PageRules.IsBlocked(address, Policies.Current.BlockedSites)) { speaking.Reply("That site is on your list of blocked sites, so I left it alone."); return false; }
        return await RememberAsync(ruling, page.Title, NoteSource.WebPage, address.GetLeftPart(UriPartial.Path));
    }

    private async Task<bool> UndoAsync(Ruling ruling)
    {
        if (notebook.LastSaved is not { } note) { speaking.Reply("There's nothing I can undo."); return false; }
        notebook.LastSaved = null;
        var (folder, pressed) = (notebook.Folder, stop.Token);
        var problems = await Task.Run(() => folder.Forget(ruling.Permit, Policies.Current, folder.PlanForget([note])));
        await notebook.Memory.SyncAsync();
        speaking.Reply(problems.Count == 0 ? "Okay, I've dropped that note." : string.Join(" ", problems), pressed);
        _ = notebook.RefreshAsync();
        return problems.Count == 0;
    }

    /// <summary>Says what's in memory, word for word. No model is needed for that, and none gets to see it.</summary>
    private async Task RecallAsync(string about, string text, bool orAsk)
    {
        var found = await stop.UnlessPressed(notebook.Memory.SearchAsync(about, all: orAsk));
        if (found.Notes.Count == 0 && found.Files.Count == 0)
        {
            // "What do you know about black holes" isn't about memory.
            if (orAsk) answering.Ask(text);
            else speaking.Reply($"I have no notes about {about}.");
            return;
        }
        var said = found.Notes.Take(3).Select(n => n.IsOwners ? $"{SayDay(n.At)} you told me: “{n.Text}”." : $"{n.Said}.").ToList();
        if (found.Notes.Count > 3) said.Add($"There are {found.Notes.Count - 3} more on the Memory page.");
        if (found.Notes.Count == 0) said.Add($"You wrote about that yourself, in {string.Join(" and ", found.Files.Take(3).Select(f => Path.GetFileNameWithoutExtension(f)))}.");
        speaking.Reply(string.Join(" ", said));
        notebook.Show(found.Notes);
    }

    private string SayDay(DateTimeOffset at)
    {
        var (day, today) = (at.LocalDateTime.Date, clock.GetLocalNow().LocalDateTime.Date);
        return day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday" : day.Year == today.Year ? $"On {day:MMMM d}" : $"On {day:MMMM d, yyyy}";
    }

    private async Task<bool> ForgetAsync(string about)
    {
        var found = await stop.UnlessPressed(notebook.Memory.SearchAsync(about, all: true));
        if (found.Notes.Count == 0)
        {
            speaking.Reply(found.Files.Count == 0 ? $"I have no notes about {about}." : $"Only what you wrote yourself in {string.Join(" and ", found.Files.Take(3))} mentions that, so change it there.");
            return false;
        }
        if (found.Notes.Count > 20) { speaking.Reply($"That fits {found.Notes.Count} notes. Say it more exactly, or delete them on the Memory page."); return false; }
        return await notebook.ForgetAsync(found.Notes, found.Files);
    }
}
