using DotNetCore.CAP;
using DotNetCore.CAP.Internal;
using DotNetCore.CAP.Messages;
using DotNetCore.CAP.Persistence;
using DotNetCore.CAP.PostgreSql;
using DotNetCore.CAP.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Events;

/// <summary>
/// CAP's own storage, except for how it finds what has to be tried again:
/// <list type="bullet">
/// <item>CAP has a single limit for how often something is tried, whether Kafka doesn't take an event or somebody can't be told about it.
/// The second has to end some day, and the first never, or an event would be lost in a long outage. So <see cref="PublishEvents"/>
/// publishes, without a limit, and CAP itself finds nothing to publish.</item>
/// <item>CAP takes any 200, which can be the same ones each time. Here those come first that were tried least often, so nothing waits behind
/// events that never work.</item>
/// <item>One that can't be read stops CAP's whole look. Here it is set aside, and the others go on.</item>
/// </list>
/// </summary>
internal sealed class EventStorage(
    IOptions<PostgreSqlOptions> database, IOptions<CapOptions> options, IStorageInitializer tables, ISerializer serializer, ISnowflakeId ids, IServiceScopeFactory scopes, EventsLog log)
    : PostgreSqlDataStorage(database, options, tables, serializer, ids), IDataStorage
{
    /// <summary>How many are read in one go.</summary>
    public const int AtOnce = 200;

    private readonly int _mostTries = options.Value.FailedRetryCount;
    private readonly ISerializer _serializer = serializer;

    /// <summary>Events that Kafka doesn't have yet.</summary>
    /// <returns>Up to <see cref="AtOnce"/>, and whether there may be more.</returns>
    public Task<(IReadOnlyList<MediumMessage> Events, bool AreMore)> FindUnpublishedAsync(CancellationToken cancellationToken) =>
        FindAsync<SavedEvent>(saved => saved, cancellationToken);

    Task<IEnumerable<MediumMessage>> IDataStorage.GetPublishedMessagesOfNeedRetry(TimeSpan lookbackSeconds) => Task.FromResult<IEnumerable<MediumMessage>>([]);

    async Task<IEnumerable<MediumMessage>> IDataStorage.GetReceivedMessagesOfNeedRetry(TimeSpan lookbackSeconds)
    {
        var before = DateTime.Now - lookbackSeconds;
        return (await FindAsync<ReceivedEvent>(received => received.Where(one => one.Retries < _mostTries && one.Added < before), CancellationToken.None)).Events;
    }

    private async Task<(IReadOnlyList<MediumMessage> Events, bool AreMore)> FindAsync<TEvent>(Func<IQueryable<TEvent>, IQueryable<TEvent>> choose, CancellationToken cancellationToken)
        where TEvent : StoredEvent
    {
        await using var scope = scopes.CreateAsyncScope();
        var all = scope.ServiceProvider.GetRequiredService<EventsDbContext>().Set<TEvent>();
        var found = await choose(all.AsNoTracking().Where(one => one.StatusName == StoredEvent.Waiting || one.StatusName == StoredEvent.Failed))
            .OrderBy(one => one.Retries).ThenBy(one => one.Added).Take(AtOnce).ToListAsync(cancellationToken);
        var readable = new List<MediumMessage>();
        foreach (var one in found)
        {
            if (Read(one.Content) is { } origin)
            {
                readable.Add(new() { DbId = $"{one.Id}", Origin = origin, Retries = one.Retries, Added = one.Added });
                continue;
            }

            await all.Where(it => it.Id == one.Id).ExecuteUpdateAsync(change => change.SetProperty(it => it.StatusName, StoredEvent.SetAside), cancellationToken);
            log.CannotRead(one.Id, one.Name);
        }

        return (readable, found.Count == AtOnce);
    }

    /// <returns>Null if this isn't an event.</returns>
    private Message? Read(string? content)
    {
        try
        {
            var message = _serializer.Deserialize(content!);
            return message?.GetId() is null || message.GetName() is null ? null : message;
        }
        catch (Exception)
        {
            return null; // nothing here needs anything but the text, so that is what's wrong
        }
    }
}

/// <summary>
/// CAP makes its tables whenever it starts, and only logs it when it may not. Ours come from a migration, like all others
/// (<see cref="EventsDbContext"/>).
/// </summary>
internal sealed class TablesFromMigrations : IStorageInitializer
{
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public string GetPublishedTableName() => $"{EventsDbContext.Schema}.published";

    public string GetReceivedTableName() => $"{EventsDbContext.Schema}.received";

    /// <summary>There is no such table. CAP uses it only with <c>UseStorageLock</c>, and we don't need that: whoever hears of an event twice ignores it.</summary>
    public string GetLockTableName() => $"{EventsDbContext.Schema}.lock";
}
