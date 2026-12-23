using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Banks;

/// <summary>For what a copy of the server does by itself, and for requests that wait for each other in the database.</summary>
internal static class Waiting
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>
    /// A clock that stands still. A copy of the server looks for its work when it starts, by its own clock, and then no more:
    /// so each does only what the test wants to see.
    /// </summary>
    public static FakeTimeProvider InMinutes(int minutes) => new(DateTimeOffset.UtcNow.AddMinutes(minutes));

    /// <summary>A copy of the server works in the background, so its work is done a moment later.</summary>
    /// <param name="clock">Goes on by a minute each time, for work that may need another try because the computer is busy.</param>
    public static async Task UntilAsync(Func<Task<bool>> isSo, FakeTimeProvider? clock = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancelled);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (!await isSo())
        {
            await Task.Delay(100, limit.Token);
            clock?.Advance(TimeSpan.FromMinutes(1));
        }
    }

    /// <summary>How many permissions Payzo still has to give back.</summary>
    public static Task<string> UnusedAsync(this PayzoServer server, string database) => server.AskAsync("select count(*) from banks.unused_permissions", database);

    /// <summary>Until so many requests wait in this database for somebody else.</summary>
    public static Task UntilWaitingAsync(this PayzoServer server, string database, int requests) => UntilAsync(async () =>
        await server.AskAsync($"select count(*) from pg_stat_activity where datname = '{database}' and wait_event_type = 'Lock'", database) == $"{requests}");
}
