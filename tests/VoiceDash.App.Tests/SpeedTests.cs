using VoiceDash.Core.Tests;
using Xunit.Abstractions;

namespace VoiceDash.App.Tests;

/// <summary>From the words until the answer is on screen, without the time that Claude or a website needs.</summary>
public class SpeedTests(ITestOutputHelper output)
{
    private int _turn;

    private static async Task Answered(Rig rig, string typed)
    {
        var answered = new TaskCompletionSource();
        void Added(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) { if (e.NewItems?[0] is LogEntry { IsYou: false }) answered.TrySetResult(); }
        rig.Center.Log.CollectionChanged += Added;
        rig.Center.HandleTyped(typed);
        await answered.Task.WaitAsync(TimeSpan.FromSeconds(60));
        rig.Center.Log.CollectionChanged -= Added;
    }

    [Fact]
    public void Carries_out_a_command() => Rig.Run(rig =>
    {
        string[] typed = ["what time is it", "volume to 40", "open my downloads folder", "how full is the battery", "what's the date today"];
        return Speed.Within(5, output, () => Answered(rig, typed[_turn++ % typed.Length]), between: () => rig.Idle(15));
    });

    [Fact]
    public void Hands_a_question_to_Claude() => Rig.Run(async rig =>
    {
        await Speed.Within(5, output, () => Answered(rig, $"how far away is star number {_turn++} from here"), between: () => rig.Idle(15));
        Assert.Equal(_turn, rig.Code.Asked.Count);
    });
}
