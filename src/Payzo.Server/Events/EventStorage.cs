using DotNetCore.CAP;
using DotNetCore.CAP.Internal;
using DotNetCore.CAP.Persistence;
using DotNetCore.CAP.PostgreSql;
using DotNetCore.CAP.Serialization;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Events;

/// <summary>
/// CAP's own storage, except for one thing. CAP has a single limit for how often something is tried, whether Kafka doesn't take an
/// event or somebody can't be told about it. The second has to end some day, and the first never, or an event would be lost in a
/// long outage. So <see cref="PublishEvents"/> publishes, without a limit, and CAP itself finds nothing to publish.
/// </summary>
internal sealed class EventStorage(
    IOptions<PostgreSqlOptions> database, IOptions<CapOptions> options, IStorageInitializer tables, ISerializer serializer, ISnowflakeId ids)
    : PostgreSqlDataStorage(database, options, tables, serializer, ids), IDataStorage
{
    private readonly PostgreSqlDataStorage _withoutLimit = new(
        database, Options.Create(new CapOptions { Version = options.Value.Version, FailedRetryCount = int.MaxValue }), tables, serializer, ids);

    /// <summary>Some of the events that Kafka doesn't have yet, up to <see cref="AtOnce"/>.</summary>
    public async Task<IReadOnlyList<MediumMessage>> FindUnpublishedAsync() => [.. await _withoutLimit.GetPublishedMessagesOfNeedRetry(TimeSpan.Zero)];

    /// <summary>CAP reads no more in one go.</summary>
    public const int AtOnce = 200;

    Task<IEnumerable<MediumMessage>> IDataStorage.GetPublishedMessagesOfNeedRetry(TimeSpan lookbackSeconds) => Task.FromResult<IEnumerable<MediumMessage>>([]);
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
