global using static VoiceDash.Core.Tests.Examples;

namespace VoiceDash.Core.Tests;

/// <summary>Several examples of one thing are one test. It goes through all of them, and names each one that's wrong.</summary>
internal static class Examples
{
    public static void Each<T>(IEnumerable<T> examples, Action<T> check) => Assert.All(examples, check);
    public static void Each<A, B>(IEnumerable<(A, B)> examples, Action<A, B> check) => Assert.All(examples, e => check(e.Item1, e.Item2));
    public static void Each<A, B, C>(IEnumerable<(A, B, C)> examples, Action<A, B, C> check) => Assert.All(examples, e => check(e.Item1, e.Item2, e.Item3));
    public static void Each<A, B, C, D>(IEnumerable<(A, B, C, D)> examples, Action<A, B, C, D> check) =>
        Assert.All(examples, e => check(e.Item1, e.Item2, e.Item3, e.Item4));
    public static void Each<A, B, C, D, E>(IEnumerable<(A, B, C, D, E)> examples, Action<A, B, C, D, E> check) =>
        Assert.All(examples, e => check(e.Item1, e.Item2, e.Item3, e.Item4, e.Item5));

    public static Task EachAsync<T>(IEnumerable<T> examples, Func<T, Task> check) => Assert.AllAsync(examples, check);
    public static Task EachAsync<A, B>(IEnumerable<(A, B)> examples, Func<A, B, Task> check) => Assert.AllAsync(examples, e => check(e.Item1, e.Item2));
}
