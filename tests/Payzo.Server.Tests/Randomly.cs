using FsCheck;
using FsCheck.Fluent;

namespace Payzo.Server.Tests;

/// <summary>
/// Tests with made-up cases, by FsCheck. When it finds a mistake, it looks for a smaller case that shows the same one, and
/// says what it was and how to run it again. Keep such a case as an ordinary test.
/// </summary>
internal static class Randomly
{
    /// <param name="cases">Makes them up.</param>
    /// <param name="smaller">Cases that are a little simpler than one that failed.</param>
    /// <param name="holds">Asserts what has to be true for each.</param>
    /// <param name="count">How many to try.</param>
    public static Task CheckAsync<T>(Gen<T> cases, Func<T, IEnumerable<T>> smaller, Func<T, Task> holds, int count) =>
        // FsCheck waits for each case and keeps this thread busy meanwhile.
        Task.Run(() => Check.One(Config.QuickThrowOnFailure.WithMaxTest(count), Prop.ForAll(Arb.From(cases, smaller), holds)), TestContext.Current.CancellationToken);

    /// <summary>The same list with one thing left out, each in turn.</summary>
    public static IEnumerable<IReadOnlyList<T>> WithoutOne<T>(IReadOnlyList<T> list) =>
        Enumerable.Range(0, list.Count).Select(left => (IReadOnlyList<T>)[.. list.Take(left), .. list.Skip(left + 1)]);
}
