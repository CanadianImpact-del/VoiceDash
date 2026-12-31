using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>An exchange on the History page.</summary>
internal sealed record ExchangeRow(Exchange Exchange)
{
    public string Question => Exchange.Question;
    public string Answer => Exchange.Answer;
    public string When => $"{Exchange.At.ToLocalTime():ddd d MMM yyyy, h:mm tt} · {Exchange.Model}{(Exchange.CanAge ? " · can go out of date" : "")}";
}

/// <summary>Questions asked out loud and their answers, kept only when the owner wants that, and what the History page shows of them.</summary>
internal sealed class KeptAnswers(Database database, AppSettings settings, WhoAsks who, Thinking thinking, StopSwitch stop, Questions questions, Speaking speaking, TimeProvider clock) : Observable
{
    private static readonly TimeSpan SameConversation = TimeSpan.FromMinutes(30);

    private long _conversation;
    private DateTimeOffset _lastExchange;
    private bool _dontSave;

    private DateTimeOffset Now => clock.GetLocalNow();

    /// <summary>The owner turned keeping them on or off, and everything has to go by that.</summary>
    public event Action? Turned;

    public Conversations All { get; } = new(database);

    /// <summary>The number of the last answer, when it was kept or came from here. For "forget that answer".</summary>
    public long? Last { get; set; }

    public bool Allowed => Policies.Current.MayConversations;
    public bool On => Policies.Current.Conversations;

    /// <summary>Nothing is kept until the next conversation, or until this is turned off.</summary>
    public bool DontSave { get => _dontSave; set => Set(ref _dontSave, value); }

    public int Days
    {
        get => settings.ConversationDays;
        set
        {
            settings.ConversationDays = Math.Clamp(value, 1, Conversations.MostDays);
            settings.Save();
            _ = TrimAsync();
        }
    }

    private async Task TrimAsync() { await All.TrimAsync(settings.ConversationDays, Now); await RefreshAsync(); }

    public void Turn(bool on)
    {
        settings.SaveConversations = on;
        settings.Save();
        Turned?.Invoke();
    }

    public void ApplySettings()
    {
        _ = All.TrimAsync(settings.ConversationDays, Now);
        Raise(nameof(On));
        Raise(nameof(Allowed));
    }

    public void NewConversation()
    {
        _conversation = 0;
        Last = null;
        DontSave = false;
    }

    /// <summary>Only what was asked out loud, by the wake word or right after an answer. Typed words are never kept.</summary>
    public async Task KeepAsync(string question, string answer, string model, bool lasting)
    {
        Last = null;
        if (!On || DontSave || !who.Aloud) return;
        if (_conversation == 0 || Now - _lastExchange > SameConversation) _conversation = Now.ToUnixTimeMilliseconds();
        _lastExchange = Now;
        Last = await All.SaveAsync(question, answer, model, _conversation, lasting && !who.FollowUp, Now, settings.ConversationDays, Privacy.Filter);
    }

    /// <summary>An answer that can be given again, or offered. Null: a model has to be asked.</summary>
    /// <param name="model">Only from this one.</param>
    public Task<EarlierAnswer?> FindAsync(string question, string? model) =>
        stop.UnlessPressed(thinking.SearchAsync(() => All.FindAsync(question, Now, settings.ConversationDays, model)));

    public async Task<bool> ClearAsync()
    {
        if (await questions.ApproveAsync(PolicyAction.ChangeMemory, "Delete every question and answer VoiceDash has kept? This can't be undone.", "Okay, I kept them.") is null) return false;
        var pressed = stop.Token;
        bool done = await All.ClearAsync();
        Last = null;
        speaking.Reply(done ? "Your history is empty." : "I couldn't delete it.", pressed);
        _ = RefreshAsync();
        return done;
    }

    // ---------- the page ----------

    public ObservableCollection<ExchangeRow> Rows { get; } = [];
    public string Notice { get; private set; } = "";

    public async Task RefreshAsync(string about = "")
    {
        var found = await All.SearchAsync(about);
        Rows.Clear();
        foreach (var e in found ?? []) Rows.Add(new(e));
        Notice = found is null ? "The history can't be read right now." : found.Count > 0 ? "" : about.Trim().Length > 0 ? "Nothing found." : !Allowed ? "Your organization doesn't allow keeping questions." : "Nothing kept.";
        Raise(nameof(Notice));
    }

    public async Task DeleteAsync(ExchangeRow row)
    {
        if (await All.DeleteAsync(row.Exchange.Id)) Rows.Remove(row);
        if (Last == row.Exchange.Id) Last = null;
    }

    public async Task ExportAsync(string to)
    {
        var all = await All.SearchAsync("", most: 1_000_000) ?? throw new IOException("The history can't be read right now.");
        await File.WriteAllTextAsync(to, JsonSerializer.Serialize(all.Select(e => new { e.At, e.Model, e.Question, e.Answer, e.CanAge }),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }
}
