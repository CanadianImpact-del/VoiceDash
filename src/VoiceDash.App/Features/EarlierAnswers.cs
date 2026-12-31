using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>Gives an answer again when nothing about it can have changed, and answers what the owner asks about the history.</summary>
internal sealed class EarlierAnswers(KeptAnswers kept, IFeatureHost host, WhoAsks who, Understanding understanding, UnheardByClaude unheard, LastRequest lastRequest, StopSwitch stop,
    Questions questions, Speaking speaking) : IFeature
{
    /// <summary>The last question for a model. For "ask again".</summary>
    public (string Question, bool ForClaude)? LastAsked { get; set; }

    public IReadOnlyList<Ability> Abilities => [new(CommandKind.Earlier, RunAsync)];

    /// <summary>Gives or offers an earlier answer. True when no model is needed now.</summary>
    /// <param name="askClaude">What happens when it's offered and the owner wants a new one, without the local model.</param>
    /// <param name="phrase">Its number in the history.</param>
    public async Task<bool> GiveAsync(string question, bool forClaude, Func<Task<string>> askClaude, Stopwatch clock, long? phrase)
    {
        if (!kept.On || await kept.FindAsync(question, forClaude ? "Claude" : null) is not { } earlier) return false;
        var e = earlier.Exchange;
        LastAsked = (question, forClaude);
        if (earlier.Same)
        {
            Give($"You asked this {SayWhen(e.At)}. ");
            return true;
        }
        lastRequest.Route("history", clock.Elapsed, "offered", phrase);
        bool aloud = who.Aloud;
        questions.Ask($"I answered something similar {SayWhen(e.At)}: “{e.Question.TrimEnd('?', '.')}”. Want that one?",
            understanding.YesNo(() => Give(""), () => { who.Aloud = aloud; stop.Unwaited(host.AskAgainAsync(question, forClaude, askClaude)); }), buttons: true);
        return true;

        // Only words: whatever was done for the question back then isn't done again, and no model gets to read this.
        void Give(string lead)
        {
            unheard.Reused = e.Question;
            kept.Last = e.Id;
            speaking.Reply(lead + e.Answer);
            speaking.Show($"From your history, {(e.Model == "Claude" ? "worded by Claude" : "worded on this PC")}. Say “{understanding.Name}ask again” for a new answer.");
            lastRequest.Route("history", clock.Elapsed, "reused", phrase);
        }
    }

    private string SayWhen(DateTimeOffset at)
    {
        var (day, today) = (at.ToLocalTime().Date, host.Now.LocalDateTime.Date);
        return (today - day).Days switch
        {
            <= 0 => "earlier today",
            1 => "yesterday",
            < 7 => $"on {day:dddd}",
            _ => day.Year == today.Year ? $"on {day:MMMM d}" : $"on {day:MMMM d, yyyy}",
        };
    }

    private async Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling)
    {
        switch (command.Target)
        {
            case "again":
                var (question, forClaude) = command.Text is { } q ? (q, false) : LastAsked ?? ("", false);
                if (question.Length == 0) { speaking.Reply("There's no question I can ask again."); return false; }
                stop.Unwaited(host.AskAgainAsync(question, forClaude));
                return true;
            case "pause": kept.DontSave = true; speaking.Reply(kept.On ? "Okay, I won't save this conversation." : "I'm not saving conversations."); return true;
            case "resume": kept.DontSave = false; speaking.Reply(kept.On ? "Okay, I'll save it again." : "Saving conversations is turned off. You can turn it on on the History page."); return kept.On;
            case "clear": return await kept.ClearAsync();
            case "forget":
                if (kept.Last is not { } id) { speaking.Reply("I haven't kept that answer."); return false; }
                kept.Last = null;
                var pressed = stop.Token;
                speaking.Reply(await kept.All.DeleteAsync(id) ? "Forgotten." : "I couldn't delete it.", pressed);
                _ = kept.RefreshAsync();
                return true;
        }
        if (!kept.On) { speaking.Reply("I don't keep what you ask. You can turn that on on the History page."); return false; }
        if (command.Target == "asked" && command.Text is null)
        {
            if (LastAsked is not { } last) { speaking.Reply("Ask me something first."); return false; }
            var before = await stop.UnlessPressed(kept.All.AskedAsync(last.Question, kept.Last ?? 0));
            speaking.Reply(before is null ? "Not that I know of." : $"Yes, {SayWhen(before.At)}.");
            return true;
        }
        var (since, until, about) = Period.Span(command.Text ?? "", host.Now);
        var found = await stop.UnlessPressed(kept.All.SearchAsync(about, since, until, 20));
        if (found is null) { speaking.Reply("I can't read the history right now."); return false; }
        if (found.Count == 0) { speaking.Reply(command.Target == "asked" ? "Not that I know of." : "I can't find anything about that in the history."); return true; }
        var hit = found[0];
        speaking.Reply(command.Target == "asked" ? $"Yes, {SayWhen(hit.At)} you asked: “{hit.Question}”." : $"{Wording.Capitalize(SayWhen(hit.At))} you asked: “{hit.Question}”. I said: “{hit.Answer}”" +
            (found.Count > 1 ? $" There {(found.Count == 2 ? "is one more" : $"are {found.Count - 1} more")} on the History page." : ""));
        return true;
    }
}
