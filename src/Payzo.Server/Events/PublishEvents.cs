using System.Diagnostics;
using Confluent.Kafka;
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

    /// <summary>
    /// Kafka can't be reached, or has no time or nobody in charge just now. Whatever else it says is about this one event, and the next one may
    /// be fine.
    /// </summary>
    private static readonly HashSet<ErrorCode> NobodyThere =
    [
        ErrorCode.Local_Transport, ErrorCode.Local_AllBrokersDown, ErrorCode.Local_Resolve, ErrorCode.Local_Ssl, ErrorCode.Local_Authentication, ErrorCode.Local_TimedOut,
        ErrorCode.Local_MsgTimedOut, ErrorCode.Local_TimedOutQueue, ErrorCode.RequestTimedOut, ErrorCode.NetworkException, ErrorCode.BrokerNotAvailable, ErrorCode.LeaderNotAvailable,
        ErrorCode.NotLeaderForPartition, ErrorCode.NotEnoughReplicas, ErrorCode.NotEnoughReplicasAfterAppend,
    ];

    private static readonly TimeSpan OfferAgainAfter = TimeSpan.FromMinutes(1);

    /// <summary>The events that Kafka doesn't take, and when it last said so.</summary>
    private readonly Dictionary<string, long> _refused = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var counted = 0L; // by a clock that nobody sets
        while (true)
        {
            var wait = LookEvery;
            try
            {
                wait = await PublishAsync(stoppingToken);
                if (counted == 0 || Stopwatch.GetElapsedTime(counted) >= CountEvery)
                {
                    counted = Stopwatch.GetTimestamp();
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
        var (unpublished, areMore) = await ((EventStorage)storage).FindUnpublishedAsync(cancellationToken);
        var isAnyTaken = false;
        foreach (var saved in unpublished)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var wasRefused = _refused.TryGetValue(saved.DbId, out var refusedAt);
            if (wasRefused && Stopwatch.GetElapsedTime(refusedAt) < OfferAgainAfter)
            {
                continue;
            }

            var result = await kafka.SendAsync(saved);
            if (result.Succeeded)
            {
                log.KafkaAnswers(true);
                isAnyTaken = true;
                _refused.Remove(saved.DbId);
                continue;
            }

            var why = (result.Exception?.InnerException as KafkaException)?.Error.Code;
            if (why is { } code && NobodyThere.Contains(code))
            {
                log.KafkaAnswers(false);
                return WaitForKafka; // the others wouldn't get there either
            }

            _refused[saved.DbId] = Stopwatch.GetTimestamp();
            if (!wasRefused)
            {
                log.KafkaRefuses(saved.DbId, why?.ToString() ?? result.Exception?.InnerException?.GetType().Name ?? "no reason");
            }
        }

        return areMore && isAnyTaken ? TimeSpan.Zero : LookEvery;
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
            await database.ReceivedAndSetAside(mostTries).LongCountAsync(cancellationToken) + await database.SavedAndSetAside().LongCountAsync(cancellationToken));
    }
}
