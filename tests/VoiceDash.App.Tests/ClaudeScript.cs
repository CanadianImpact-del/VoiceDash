using System.Text.Json.Nodes;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>A model that says the lines it was given, one after the other, whatever it's told.</summary>
internal sealed class ScriptedTalk(Queue<string> replies, List<string> heard) : ISkillTalk
{
    public string Model => "Claude";
    public Task<string> NextAsync(string system, IReadOnlyList<SkillLine> lines, JsonObject schema, CancellationToken ct)
    {
        heard.Add(system + "\n" + string.Join('\n', lines.Select(l => l.Text)));
        return replies.TryDequeue(out var reply) ? reply == "gone" ? Task.FromException<string>(new IOException("gone")) : Task.Run(() => reply, ct) : Task.Delay(Timeout.Infinite, ct).ContinueWith<string>(_ => throw new OperationCanceledException(ct), TaskScheduler.Default);
    }
    public void Dispose() { }
}
