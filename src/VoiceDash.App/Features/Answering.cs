using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>A question that's no command, on its way to whoever has an answer.</summary>
/// <param name="ForClaude">Claude was asked by name, so no other model gets it.</param>
/// <param name="AskClaude">What the last one in the chain does. Returns how it went, for the history.</param>
/// <param name="Again">A new answer is wanted, whatever was answered before.</param>
/// <param name="Phrase">Its number in the history.</param>
/// <param name="Stop">Cancelled when the owner presses Emergency stop.</param>
internal sealed record OwnersQuestion(string Words, bool ForClaude, Func<Task<string>> AskClaude, bool Again, long? Phrase, CancellationToken Stop)
{
    public Stopwatch Clock { get; } = Stopwatch.StartNew();
    /// <summary>Why the model on this PC left it to Claude.</summary>
    public ClaudeReason Reason { get; set; }
}

/// <summary>A link in the chain of those who may have an answer.</summary>
internal interface IAnswers
{
    /// <returns>False when the next one has to try.</returns>
    Task<bool> AnswerAsync(OwnersQuestion question);
}

/// <summary>Finds an answer to what a feature can't answer itself.</summary>
internal interface IAnswering
{
    /// <summary>A question, for whichever model it's meant for.</summary>
    /// <param name="said">The whole phrase.</param>
    void Ask(string said);
    /// <summary>The same, for a new answer whatever was answered before.</summary>
    /// <param name="askClaude">What happens without the local model. Left out, Claude gets the question as it is.</param>
    Task AskAgainAsync(string question, bool forClaude, Func<Task<string>>? askClaude = null);
    /// <summary>Nothing goes by that name. A model may know what was meant.</summary>
    /// <param name="said">The whole phrase.</param>
    void Unknown(string name, string said);
}

/// <summary>Takes a question along the chain until somebody answers it: the history, the model on this PC, and Claude, who always has something to say.</summary>
/// <param name="askPage">For a question about the page in the browser.</param>
internal sealed class Answering(ClaudeTalk claude, Func<string, Task> askPage, Models models, Understanding understanding, LastRequest lastRequest, StopSwitch stop, Speaking speaking) : IFeature, IAnswering
{
    private const string NothingAsked = "There's nothing waiting for a yes or no.";

    /// <summary>They're asked in this order.</summary>
    public IReadOnlyList<IAnswers> Chain { get; set; } = [];

    public IReadOnlyList<Ability> Abilities =>
    [
        new(CommandKind.None, (_, _, _) => { }),
        new(CommandKind.AskClaude, (c, phrase, _) => Ask(c.Text ?? phrase.Text, phrase.Text)),
        new(CommandKind.NewConversation, (_, _, _) => claude.StartOver()),
        new(CommandKind.Confirm, (_, phrase, _) => Yes(phrase.Text)),
        new(CommandKind.Deny, (_, _, _) => speaking.Reply(NothingAsked)),
    ];

    /// <summary>"Would you like me to suggest wording?" - "Yes please."</summary>
    private void Yes(string text)
    {
        if (claude.AskedBack) stop.Unwaited(lastRequest.ToClaudeAsync(() => claude.AskAsync(understanding.WithoutName(text))));
        else speaking.Reply(NothingAsked);
    }

    public void Ask(string said) => Ask(understanding.WithoutName(said), said);

    private void Ask(string question, string said) => stop.Unwaited(CommandParser.IsAboutPage(question)
        ? askPage(question) // "Hey Claude, summarize this page"
        : AnswerAsync(question, understanding.Parser.IsForClaude(said), () => claude.AskAsync(question)));

    public Task AskAgainAsync(string question, bool forClaude, Func<Task<string>>? askClaude = null) => AnswerAsync(question, forClaude, askClaude ?? (() => claude.AskAsync(question)), again: true);

    /// <summary>"Open whatever I use for music": no app or website goes by that name, but a model may know what was meant.</summary>
    public void Unknown(string name, string said)
    {
        // The local model gets it only as a whole phrase: one part of several would have it redo the others.
        stop.Unwaited(understanding.Parser.ParseAll(said).Count > 1 ? lastRequest.ToClaudeAsync(Otherwise) : AnswerAsync(understanding.WithoutName(said), forClaude: false, Otherwise));

        Task<string> Otherwise()
        {
            if (models.ClaudeReady) return claude.AskAsync(said);
            speaking.Reply($"I couldn't find {name} on your dashboard. You can add it with the Add app button.");
            return Task.FromResult("not found");
        }
    }

    private async Task AnswerAsync(string words, bool forClaude, Func<Task<string>> askClaude, bool again = false)
    {
        var question = new OwnersQuestion(words, forClaude, askClaude, again, lastRequest.PassOn(), stop.Token);
        foreach (var one in Chain)
            if (await one.AnswerAsync(question)) return;
    }
}
