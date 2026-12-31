using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>An exchange on the History page.</summary>
public sealed record ExchangeRow(Exchange Exchange)
{
    public string Question => Exchange.Question;
    public string Answer => Exchange.Answer;
    public string When => $"{Exchange.At.ToLocalTime():ddd d MMM yyyy, h:mm tt} · {Exchange.Model}{(Exchange.CanAge ? " · can go out of date" : "")}";
}

// Questions asked out loud and their answers, kept only when the user wants that, and given again only when nothing can have changed.
public sealed partial class CommandCenter
{
    /// <summary>The phrase being handled was spoken. Goes along with everything it starts, as InFollowUp does.</summary>
    private static readonly AsyncLocal<bool> InVoice = new();
    private static readonly TimeSpan SameConversation = TimeSpan.FromMinutes(30);

    private readonly Conversations _conversations;
    private long _conversation;
    private DateTimeOffset _lastExchange;
    private long? _keptLast;                              // for "forget that answer"
    private (string Question, bool ForClaude)? _askedLast; // for "ask again"
    private string? _reused;                              // a question whose old answer was just given: Claude doesn't know about it
    private bool _dontSave;

    public ObservableCollection<ExchangeRow> ExchangeRows { get; } = [];
    public string HistoryNotice { get; private set; } = "";
    public bool MaySaveConversations => Rules.MayConversations;
    public bool ConversationsOn => Rules.Conversations;

    /// <summary>Nothing is kept until the next conversation, or until this is turned off.</summary>
    public bool DontSave { get => _dontSave; set => Set(ref _dontSave, value); }

    public int ConversationDays
    {
        get => _settings.ConversationDays;
        set
        {
            _settings.ConversationDays = Math.Clamp(value, 1, Conversations.MostDays);
            _settings.Save();
            _ = TrimAsync();
        }
    }

    private async Task TrimAsync() { await _conversations.TrimAsync(_settings.ConversationDays, Now); await RefreshConversationsAsync(); }

    public void TurnConversations(bool on)
    {
        _settings.SaveConversations = on;
        _settings.Save();
        ApplySettings();
    }

    private void NewConversation()
    {
        _conversation = 0;
        _keptLast = null;
        _reused = null;
        _answeredHere = null;
        _saidHere.Clear();
        DontSave = false;
    }

    // ---------- keeping ----------

    /// <summary>Only what was asked out loud, by the wake word or right after an answer. Typed words are never kept.</summary>
    private async Task KeepAsync(string question, string answer, string model, bool lasting)
    {
        _keptLast = null;
        if (!ConversationsOn || DontSave || !InVoice.Value) return;
        if (_conversation == 0 || Now - _lastExchange > SameConversation) _conversation = Now.ToUnixTimeMilliseconds();
        _lastExchange = Now;
        _keptLast = await _conversations.SaveAsync(question, answer, model, _conversation, lasting && !InFollowUp.Value, Now, _settings.ConversationDays, Privacy.Filter);
    }

    // ---------- giving again ----------

    /// <summary>Gives or offers an earlier answer. True when no model is needed now.</summary>
    private async Task<bool> FromEarlierAsync(string phrase, bool forClaude, Func<Task<string>> askClaude, System.Diagnostics.Stopwatch clock, long? started)
    {
        if (!ConversationsOn || await _stop.UnlessPressed(LookBackAsync(() => _conversations.FindAsync(phrase, Now, _settings.ConversationDays, forClaude ? "Claude" : null))) is not { } earlier) return false;
        var e = earlier.Exchange;
        _askedLast = (phrase, forClaude);
        if (earlier.Same)
        {
            Give($"You asked this {SayWhen(e.At)}. ", "reused");
            return true;
        }
        LogRoute("history", clock.Elapsed, "offered", started);
        bool voice = InVoice.Value;
        _questions.Ask($"I answered something similar {SayWhen(e.At)}: “{e.Question.TrimEnd('?', '.')}”. Want that one?", said => _parser.Parse(said).Kind switch
        {
            CommandKind.Confirm => () => Give("", "reused"),
            CommandKind.Deny => () => { InVoice.Value = voice; _stop.Unwaited(RouteAsync(phrase, forClaude, askClaude, again: true)); }
            ,
            _ => null,
        }, buttons: true);
        return true;

        // Only words: whatever was done for the question back then isn't done again, and no model gets to read this.
        void Give(string lead, string how)
        {
            _reused = e.Question;
            _keptLast = e.Id;
            Reply(lead + e.Answer);
            Show($"From your history, {(e.Model == "Claude" ? "worded by Claude" : "worded on this PC")}. Say “{WakeDisplay}ask again” for a new answer.");
            LogRoute("history", clock.Elapsed, how, started);
        }
    }

    /// <summary>"And why is that?" needs what came before. Only the owner's own question goes along, never the old answer.</summary>
    private string AfterReuse(bool question)
    {
        if (!question || _reused is not { } before) return "";
        _reused = null;
        return $"(Just before, the user asked {JsonSerializer.Serialize(before)} and got an answer from their history.) ";
    }

    // ---------- what the local model said ----------

    private (string Question, string Answer, DateTimeOffset At)? _answeredHere; // the last thing said, when the local model said it: Claude didn't hear that
    private readonly HashSet<string> _saidHere = [];                            // its longer answers in this conversation
    private string _before = "";                                                // goes to Claude ahead of the next question

    /// <summary>
    /// "You already told me that" makes no sense to Claude when the local model did the telling. Only then does its last answer go along:
    /// never something from memory, and never anything that looks like a secret.
    /// </summary>
    private bool TellClaude(string phrase, ClaudeReason reason)
    {
        var last = _answeredHere;
        _answeredHere = null; // from here on Claude has the last word
        if (last is not { } l || Now - l.At > TimeSpan.FromMinutes(10) || !(reason == ClaudeReason.SaidBefore || LocalRouter.LooksBack(phrase))
            || Privacy.Filter.Clean(l.Question + "\n" + l.Answer).Found) return false;
        _before = $"(Just before, the user said {JsonSerializer.Serialize(l.Question)} and the small model on this PC, not you, answered {JsonSerializer.Serialize(l.Answer)}. " +
            "The user has heard that, so don't give the same answer again.) ";
        return true;
    }

    private string SayWhen(DateTimeOffset at)
    {
        var (day, today) = (at.ToLocalTime().Date, Now.LocalDateTime.Date);
        return (today - day).Days switch
        {
            <= 0 => "earlier today",
            1 => "yesterday",
            < 7 => $"on {day:dddd}",
            _ => day.Year == today.Year ? $"on {day:MMMM d}" : $"on {day:MMMM d, yyyy}",
        };
    }

    // ---------- commands ----------

    private async Task<bool> EarlierAsync(VoiceCommand command)
    {
        switch (command.Target)
        {
            case "again":
                var (question, forClaude) = command.Text is { } q ? (q, false) : _askedLast ?? ("", false);
                if (question.Length == 0) { Reply("There's no question I can ask again."); return false; }
                _stop.Unwaited(RouteAsync(question, forClaude, () => AskClaudeAsync(question), again: true));
                return true;
            case "pause": DontSave = true; Reply(ConversationsOn ? "Okay, I won't save this conversation." : "I'm not saving conversations."); return true;
            case "resume": DontSave = false; Reply(ConversationsOn ? "Okay, I'll save it again." : "Saving conversations is turned off. You can turn it on on the History page."); return ConversationsOn;
            case "clear": return await ClearConversationsAsync();
            case "forget":
                if (_keptLast is not { } id) { Reply("I haven't kept that answer."); return false; }
                _keptLast = null;
                var stop = _stop.Token;
                Reply(await _conversations.DeleteAsync(id) ? "Forgotten." : "I couldn't delete it.", stop);
                _ = RefreshConversationsAsync();
                return true;
        }
        if (!ConversationsOn) { Reply("I don't keep what you ask. You can turn that on on the History page."); return false; }
        if (command.Target == "asked" && command.Text is null)
        {
            if (_askedLast is not { } last) { Reply("Ask me something first."); return false; }
            var before = await _stop.UnlessPressed(_conversations.AskedAsync(last.Question, _keptLast ?? 0));
            Reply(before is null ? "Not that I know of." : $"Yes, {SayWhen(before.At)}.");
            return true;
        }
        var (since, until, about) = Period.Span(command.Text ?? "", Now);
        var found = await _stop.UnlessPressed(_conversations.SearchAsync(about, since, until, 20));
        if (found is null) { Reply("I can't read the history right now."); return false; }
        if (found.Count == 0) { Reply(command.Target == "asked" ? "Not that I know of." : "I can't find anything about that in the history."); return true; }
        var hit = found[0];
        Reply(command.Target == "asked" ? $"Yes, {SayWhen(hit.At)} you asked: “{hit.Question}”." : $"{Wording.Capitalize(SayWhen(hit.At))} you asked: “{hit.Question}”. I said: “{hit.Answer}”" +
            (found.Count > 1 ? $" There {(found.Count == 2 ? "is one more" : $"are {found.Count - 1} more")} on the History page." : ""));
        return true;
    }

    public async Task<bool> ClearConversationsAsync()
    {
        if (await _questions.ApproveAsync(PolicyAction.ChangeMemory, "Delete every question and answer VoiceDash has kept? This can't be undone.", "Okay, I kept them.") is null) return false;
        var stop = _stop.Token;
        bool done = await _conversations.ClearAsync();
        _keptLast = null;
        Reply(done ? "Your history is empty." : "I couldn't delete it.", stop);
        _ = RefreshConversationsAsync();
        return done;
    }

    // ---------- the page ----------

    public async Task RefreshConversationsAsync(string about = "")
    {
        var found = await _conversations.SearchAsync(about);
        ExchangeRows.Clear();
        foreach (var e in found ?? []) ExchangeRows.Add(new(e));
        HistoryNotice = found is null ? "The history can't be read right now." : found.Count > 0 ? "" : about.Trim().Length > 0 ? "Nothing found." : !MaySaveConversations ? "Your organization doesn't allow keeping questions." : "Nothing kept.";
        Raise(nameof(HistoryNotice));
    }

    public async Task DeleteExchangeAsync(ExchangeRow row)
    {
        if (await _conversations.DeleteAsync(row.Exchange.Id)) ExchangeRows.Remove(row);
        if (_keptLast == row.Exchange.Id) _keptLast = null;
    }

    public async Task ExportConversationsAsync(string to)
    {
        var all = await _conversations.SearchAsync("", most: 1_000_000) ?? throw new IOException("The history can't be read right now.");
        await File.WriteAllTextAsync(to, JsonSerializer.Serialize(all.Select(e => new { e.At, e.Model, e.Question, e.Answer, e.CanAge }),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }
}
