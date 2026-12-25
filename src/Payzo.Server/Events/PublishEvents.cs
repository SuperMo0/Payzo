using DotNetCore.CAP;
using DotNetCore.CAP.Internal;
using DotNetCore.CAP.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Events;

/// <summary>
/// Gives Kafka the events that the servers have saved. Only the worker does this. Two workers at once can publish the same event
/// twice, which does no harm: everybody who hears of one ignores it the second time.
/// </summary>
/// <remarks>
/// CAP usually publishes from the program that saves the event, right after that. Whoever pays would then wait for Kafka, up to 17
/// seconds when it is down (docs/adr/0011-events-and-messages.md). And CAP's own look for forgotten events is made for once a
/// minute, not for somebody who waits for their message.
/// </remarks>
internal sealed class PublishEvents(IDataStorage storage, IMessageSender kafka, IServiceScopeFactory scopes, EventsLog log, IOptions<CapOptions> options) : BackgroundService
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CountEvery = TimeSpan.FromSeconds(10);

    /// <summary>While Kafka is down. Finding that out takes some seconds as well.</summary>
    private static readonly TimeSpan WaitForKafka = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var countNext = DateTimeOffset.MinValue;
        while (true)
        {
            var wait = LookEvery;
            try
            {
                wait = await PublishAsync(stoppingToken);
                if (DateTimeOffset.UtcNow >= countNext)
                {
                    countNext = DateTimeOffset.UtcNow + CountEvery;
                    log.Counted(await CountAsync(stoppingToken));
                }
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                log.CannotLook(error); // nothing is lost: whatever wasn't published is found again
            }

            await Task.Delay(wait, stoppingToken);
        }
    }

    /// <returns>How long to wait before the next look.</returns>
    private async Task<TimeSpan> PublishAsync(CancellationToken cancellationToken)
    {
        var unpublished = await ((EventStorage)storage).FindUnpublishedAsync();
        foreach (var saved in unpublished)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isTaken = (await kafka.SendAsync(saved)).Succeeded;
            log.KafkaAnswers(isTaken);
            if (!isTaken)
            {
                return WaitForKafka; // the others wouldn't get there either
            }
        }

        return unpublished.Count == EventStorage.AtOnce ? TimeSpan.Zero : LookEvery;
    }

    private async Task<EventCounts> CountAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<EventsDbContext>();
        var waiting = await database.Published.Where(saved => saved.StatusName == StoredEvent.Waiting || saved.StatusName == StoredEvent.Failed)
            .GroupBy(_ => 1).Select(all => new { Count = all.LongCount(), Oldest = all.Min(saved => saved.Added) }).SingleOrDefaultAsync(cancellationToken);
        var mostTries = options.Value.FailedRetryCount;
        return new(
            waiting?.Count ?? 0, waiting is null ? TimeSpan.Zero : DateTime.Now - waiting.Oldest,
            await database.Received.LongCountAsync(received => (received.StatusName == StoredEvent.Waiting || received.StatusName == StoredEvent.Failed) && received.Retries < mostTries, cancellationToken),
            await database.SetAside(mostTries).LongCountAsync(cancellationToken));
    }
}
