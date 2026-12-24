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
        events set-aside    lists those that were tried too often
        events try-again    tries these once more
        """;

    /// <summary>Those that were tried too often. Their messages wait until somebody has looked at them.</summary>
    public static IQueryable<ReceivedEvent> SetAside(this EventsDbContext database, int mostTries) =>
        database.Received.Where(received => received.StatusName == StoredEvent.Failed && received.Retries >= mostTries);

    /// <returns>What to print.</returns>
    public static async Task<string> RunAsync(IServiceProvider services, string command)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<EventsDbContext>();
        var setAside = database.SetAside(services.GetRequiredService<IOptions<CapOptions>>().Value.FailedRetryCount);
        switch (command)
        {
            case "send-again":
                // Whoever has been told already isn't told again, so there is no need to know which ones were lost.
                var sent = await database.Published.Where(saved => saved.StatusName == StoredEvent.Done).ExecuteUpdateAsync(
                    saved => saved.SetProperty(it => it.StatusName, StoredEvent.Waiting).SetProperty(it => it.Retries, 0).SetProperty(it => it.ExpiresAt, (DateTime?)null));
                return $"{sent} events go to Kafka again. The worker sends them within seconds, if it is running.";
            case "try-again":
                var tried = await setAside.ExecuteUpdateAsync(received => received.SetProperty(it => it.Retries, 0).SetProperty(it => it.ExpiresAt, (DateTime?)null));
                return $"{tried} events are tried again, if the worker is running.";
            case "set-aside":
                var waiting = await setAside.OrderBy(received => received.Id).ToListAsync();
                return waiting is [] ? "Nothing is set aside."
                    : string.Join(Environment.NewLine, waiting.Select(received => $"{received.Added:yyyy-MM-dd HH:mm:ss} {received.Name} {received.Content}"));
            default:
                return Help;
        }
    }
}
