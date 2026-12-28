using System.Text;
using System.Text.Json.Nodes;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>The model on this PC, carrying out a skill. It gets everything said so far each time, and is held to the schema.</summary>
public sealed class LocalSkillTalk(ILocalModel model) : ISkillTalk
{
    private const int MostText = 9000; // what fits in its memory, with room for the reply

    public string Model => "the local model";

    public Task<string> NextAsync(string system, IReadOnlyList<SkillLine> lines, JsonObject schema, CancellationToken ct)
    {
        var all = string.Join("\n\n", lines.Select(l => (l.FromModel ? "You replied: " : "") + l.Text));
        if (system.Length + all.Length > MostText) throw new InvalidOperationException("That's too much text for the local model.");
        return model.CompleteAsync(system, all, schema, ct);
    }

    public void Dispose() { }
}

/// <summary>Claude, in a session of its own: it sees nothing of other conversations, has no tools, and nothing of it is kept.</summary>
/// <param name="ask">Sends one message in the session and gives the reply. The first call gets the instructions too.</param>
public sealed class ClaudeSkillTalk(Func<string, string, CancellationToken, Task<string>> ask, Action end) : ISkillTalk
{
    private int _sent;
    private bool _started;

    public string Model => "Claude";

    public async Task<string> NextAsync(string system, IReadOnlyList<SkillLine> lines, JsonObject schema, CancellationToken ct)
    {
        // Its own replies are in the session already. What another model said before it took over isn't.
        var news = new StringBuilder();
        foreach (var line in lines.Skip(_sent).Where(l => !_started || !l.FromModel)) news.Append(line.FromModel ? "You replied: " : "").Append(line.Text).Append("\n\n");
        (_sent, _started) = (lines.Count, true);
        return await ask(Privacy.Clean(system), Privacy.Clean(news.ToString().Trim()), ct);
    }

    public void Dispose() => end();
}
