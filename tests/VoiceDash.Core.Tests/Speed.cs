using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit.Abstractions;

namespace VoiceDash.Core.Tests;

/// <summary>
/// How long something may take. With VOICEDASH_SPEED set, as in a step of its own in CI, that's measured. The limits are about 4
/// to 10 times what GitHub's machines or one busy PC needed, so they find what became much slower, and not what's a little
/// slower. Without it, the same tests only show that it works, with little data.
/// </summary>
internal static class Speed
{
    public static readonly bool Measured = Environment.GetEnvironmentVariable("VOICEDASH_SPEED") is not null;

    /// <param name="most">In milliseconds. The middle one of 40 times counts, in the best of three rounds: the first ones are slower, and something else may be going on.</param>
    /// <param name="times">So often is it done in one go.</param>
    /// <param name="between">Isn't measured.</param>
    public static async Task Within(double most, ITestOutputHelper output, Func<Task> work, int times = 1, Func<Task>? between = null)
    {
        double best = double.MaxValue;
        for (int round = 0; round < (Measured ? 3 : 1); round++)
        {
            var took = new double[Measured ? 40 : 2];
            for (int i = 0; i < took.Length; i++)
            {
                var start = Stopwatch.GetTimestamp();
                await work();
                took[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / times;
                if (between is not null) await between();
            }
            Array.Sort(took);
            best = Math.Min(best, took[took.Length / 2]);
        }
        output.WriteLine($"{best:0.00} ms. The most is {most} ms.");
        Assert.True(!Measured || best <= most, $"{best:0.00} ms, and the most is {most} ms.");
    }

    /// <summary>What this thread itself needs, however busy the PC is with something else.</summary>
    public static TimeSpan OfProcessor(Action work)
    {
        var before = Used();
        work();
        return Used() - before;
    }

    private static TimeSpan Used()
    {
        Assert.True(GetThreadTimes(GetCurrentThread(), out _, out _, out long system, out long own));
        return TimeSpan.FromTicks(system + own);
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool GetThreadTimes(IntPtr thread, out long created, out long ended, out long system, out long own);
}
