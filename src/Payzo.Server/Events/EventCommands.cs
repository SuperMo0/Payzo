using DotNetCore.CAP;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Events;

/// <summary>What the operator can do with events, as arguments of the program. They need the worker's user of the database.</summary>
internal static class EventCommands
{
    private const string Help =
        """
        events send-again   gives Kafka all events of the last days once more, for example because it has lost some
        events set-aside    lists those that were tried too often, or that nobody can read
        events try-again    tries these once more
        """;

    /// <summary>Those about which somebody couldn't be told, although it was tried often, or that can't be read. They wait until somebody has looked at them.</summary>
    public static IQueryable<ReceivedEvent> ReceivedAndSetAside(this EventsDbContext database, int mostTries) =>
        database.Received.Where(received => (received.StatusName == StoredEvent.Failed && received.Retries >= mostTries) || received.StatusName == StoredEvent.SetAside);

    /// <summary>Those that can't be read, so Kafka never got them.</summary>
    public static IQueryable<SavedEvent> SavedAndSetAside(this EventsDbContext database) => database.Published.Where(saved => saved.StatusName == StoredEvent.SetAside);

    /// <returns>What to print.</returns>
    public static async Task<string> RunAsync(IServiceProvider services, string command)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<EventsDbContext>();
        var received = database.ReceivedAndSetAside(services.GetRequiredService<IOptions<CapOptions>>().Value.FailedRetryCount);
        switch (command)
        {
            case "send-again":
                // Whoever has been told already isn't told again, so there is no need to know which ones were lost.
                var sent = await database.Published.Where(saved => saved.StatusName == StoredEvent.Done).ExecuteUpdateAsync(
                    saved => saved.SetProperty(it => it.StatusName, StoredEvent.Waiting).SetProperty(it => it.Retries, 0).SetProperty(it => it.ExpiresAt, (DateTime?)null));
                return $"{sent} events go to Kafka again. The worker sends them within seconds, if it is running.";
            case "try-again":
                var tried = await TryAgainAsync(received) + await TryAgainAsync(database.SavedAndSetAside());
                return $"{tried} events are tried again, if the worker is running.";
            case "set-aside":
                StoredEvent[] waiting = [.. await received.OrderBy(one => one.Id).ToListAsync(), .. await database.SavedAndSetAside().OrderBy(one => one.Id).ToListAsync()];
                return waiting is [] ? "Nothing is set aside."
                    : string.Join(Environment.NewLine, waiting.Select(one => $"{one.Id} {one.Added:yyyy-MM-dd HH:mm:ss} {one.Name} {one.Content}"));
            default:
                return Help;
        }

        static Task<int> TryAgainAsync<TEvent>(IQueryable<TEvent> events)
            where TEvent : StoredEvent => events.ExecuteUpdateAsync(
                one => one.SetProperty(it => it.StatusName, StoredEvent.Waiting).SetProperty(it => it.Retries, 0).SetProperty(it => it.ExpiresAt, (DateTime?)null));
    }
}
