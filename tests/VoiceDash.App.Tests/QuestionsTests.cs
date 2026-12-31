using VoiceDash.App.Services;
using VoiceDash.Core;
using VoiceDash.Core.Tests;

namespace VoiceDash.App.Tests;

/// <summary>Speaking and asking by themselves, without the rest of VoiceDash. How they work together with it is in Recorded.</summary>
public sealed class QuestionsTests : IDisposable
{
    private readonly LogLines _lines = [];
    private readonly FakeSpeaker _speaker = new();
    private readonly FakeClock _clock = new();
    private readonly InputGate _clicks = new();
    private readonly AppSettings _settings = new() { SpeakReplies = true };
    private readonly Database _database;
    private readonly Speaking _speaking;
    private readonly Questions _questions;
    private readonly AppEntry _paint = new("Paint", "mspaint.exe");

    public QuestionsTests()
    {
        TestData.Clear();
        _database = new Database(AppPaths.History, new DatabaseKey(AppPaths.HistoryKey), DatabaseTables.All, _ => { });
        _speaking = new Speaking(_lines, _speaker, _settings);
        _questions = new Questions(_speaking, new History(_database, 90), _clicks, _clock, () => PolicyRules.From(new UserChoices()), (_, _) => Task.FromResult<string?>(null));
    }

    public void Dispose() => _database.Dispose();

    private void Wait(double seconds) => _clock.Time += TimeSpan.FromSeconds(seconds);

    [Fact]
    public void A_new_question_ends_the_one_before()
    {
        var did = new List<string>();
        _questions.Ask("First?", _ => () => did.Add("first"), givenUp: () => did.Add("nobody answered the first"), buttons: true);
        _questions.Ask("Second?", words => words == "yes" ? () => did.Add("second") : null);
        Assert.True(_questions.TryAnswer("Dwayne, yes", "yes", fromVoice: true));
        Assert.Equal(["nobody answered the first", "second"], did);
        Assert.False(_lines[0].AwaitingAnswer);
        Assert.False(_questions.Pending);
        Assert.False(_questions.TryAnswer("yes", "yes", fromVoice: true)); // there's nothing to answer any more
    }

    [Fact]
    public void Other_words_end_a_question_and_are_not_its_answer()
    {
        _questions.Ask("For how long?", _ => null);
        Assert.False(_questions.TryAnswer("open Paint", "open Paint", fromVoice: false));
        Assert.Null(_questions.Open);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(16, false)] // nobody remembers any more what the yes was for
    public void Closing_an_app_needs_a_yes_in_time(double seconds, bool closes)
    {
        _questions.AskToClose(_paint, Closing);
        Assert.True(_questions.AwaitingYesNo);
        Wait(seconds);
        var answer = _questions.AnswerClosing(new VoiceCommand(CommandKind.Confirm));
        Assert.Equal((closes, closes), (answer is not null, answer?.Yes is not null));
        Assert.False(_questions.AwaitingYesNo);
        Assert.Equal(closes ? "Yes" : "Timed out", _lines[0].Answer);
    }

    [Fact]
    public void A_no_leaves_the_app_open()
    {
        _questions.AskToClose(_paint, Closing);
        Assert.Equal((null, _paint), _questions.AnswerClosing(new VoiceCommand(CommandKind.Deny)));
        Assert.Equal("No", _lines[0].Answer);
        Assert.Null(_questions.AnswerClosing(new VoiceCommand(CommandKind.Confirm))); // the question is gone
    }

    private static Ruling Closing => Ruling.On(new(PolicyAction.CloseApp, Asking.By(CommandSource.Voice)));

    [Fact]
    public async Task Only_a_click_on_the_card_itself_approves()
    {
        var first = _questions.ApproveAsync(PolicyAction.StartWork, "Start?");
        Assert.Null(await _questions.ApproveAsync(PolicyAction.StartWork, "Another?")); // one at a time, so that a button never changes its meaning
        Assert.False(_questions.TryAnswer("yes", "yes", fromVoice: true));
        Assert.Null(_questions.AnswerClosing(new VoiceCommand(CommandKind.Confirm)));
        var card = _lines[0];
        await _questions.ClickAsync(card, approve: true, IntPtr.Zero); // it has only just appeared
        Assert.False(first.IsCompleted);
        Wait(1);
        await _questions.ClickAsync(new LogEntry(Who.VoiceDash, "Start?", false) { Ticket = new ApprovalTicket(Guid.NewGuid(), PolicyAction.StartWork, _clock.Time) }, approve: true, IntPtr.Zero);
        Assert.False(first.IsCompleted);
        await _questions.ClickAsync(card, approve: true, IntPtr.Zero);
        Assert.NotNull(Ruling.On(new(PolicyAction.StartWork, Asking.By(CommandSource.Voice)), await first).Given);
        Assert.False(_questions.AwaitingClick);
    }

    [Fact]
    public void What_others_could_hear_or_read_leaves_out_the_text()
    {
        var notified = "";
        _speaking.Notified += (title, text) => notified = $"{title}: {text}";
        _speaking.Announce("Reminder", "Buy the ring.", speak: true, forAnyone: "You have a reminder.");
        Assert.Equal(("Buy the ring.", "Reminder: You have a reminder.", "You have a reminder."), (_lines[0].Text, notified, Assert.Single(_speaker.Said)));
    }

    [Fact]
    public void With_the_voice_off_nothing_counts_as_spoken()
    {
        _settings.SpeakReplies = false;
        _speaking.ApplySettings();
        _speaking.Reply("It's four.");
        Assert.False(_speaker.Enabled);
        Assert.False(_lines[0].Spoken);
    }
}
