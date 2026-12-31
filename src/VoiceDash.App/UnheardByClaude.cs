using System.Text.Json;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>What the owner was told without Claude: by the model on this PC, and from the history. Claude has to know some of it to understand what comes next.</summary>
internal sealed class UnheardByClaude(TimeProvider clock)
{
    private (string Question, string Answer, DateTimeOffset At)? _last; // the last thing said, when the local model said it
    private readonly HashSet<string> _said = [];                        // its longer answers in this conversation
    private string _before = "";                                        // goes to Claude ahead of the next question

    private DateTimeOffset Now => clock.GetLocalNow();

    /// <summary>A question whose old answer was just given.</summary>
    public string? Reused { get; set; }

    public void Answered(string question, string answer) => _last = (question, answer, Now);

    /// <summary>Something else was done after that.</summary>
    public void Over() => _last = null;

    public void Forget()
    {
        (_last, _before, Reused) = (null, "", null);
        _said.Clear();
    }

    /// <summary>The local model says the same thing every time. Short ones ("You're welcome!") may come back.</summary>
    public bool Repeats(string answer) => answer.Length > 60 && !_said.Add(answer);

    /// <summary>
    /// "You already told me that" makes no sense to Claude when the local model did the telling. Only then does its last answer go along:
    /// never something from memory, and never anything that looks like a secret.
    /// </summary>
    public bool Tell(string phrase, ClaudeReason reason)
    {
        var last = _last;
        _last = null; // from here on Claude has the last word
        if (last is not { } l || Now - l.At > TimeSpan.FromMinutes(10) || !(reason == ClaudeReason.SaidBefore || LocalRouter.LooksBack(phrase))
            || Privacy.Filter.Clean(l.Question + "\n" + l.Answer).Found) return false;
        _before = $"(Just before, the user said {JsonSerializer.Serialize(l.Question)} and the small model on this PC, not you, answered {JsonSerializer.Serialize(l.Answer)}. " +
            "The user has heard that, so don't give the same answer again.) ";
        return true;
    }

    /// <summary>What to say ahead of a question. It's for one question only.</summary>
    public string TakeBefore()
    {
        var before = _before;
        _before = "";
        return before;
    }

    /// <summary>"And why is that?" needs what came before. Only the owner's own question goes along, never the old answer.</summary>
    public string AfterReuse()
    {
        if (Reused is not { } before) return "";
        Reused = null;
        return $"(Just before, the user asked {JsonSerializer.Serialize(before)} and got an answer from their history.) ";
    }
}
