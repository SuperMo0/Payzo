using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Events;

/// <summary>
/// CAP's two tables. It would make them itself, but the server may make no tables. They look exactly as CAP wants them, also in
/// their names, so look at its <c>PostgreSqlStorageInitializer</c> whenever its version changes.
/// </summary>
internal sealed class EventsDbContext(DbContextOptions<EventsDbContext> options) : DbContext(options)
{
    public const string Schema = "events";

    /// <summary>What the servers have saved, and what became of it. It stays for days after it was published.</summary>
    public DbSet<SavedEvent> Published => Set<SavedEvent>();

    /// <summary>What came back from Kafka, and whether everybody has been told.</summary>
    public DbSet<ReceivedEvent> Received => Set<ReceivedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new SavedEvent.Configuration());
        modelBuilder.ApplyConfiguration(new ReceivedEvent.Configuration());
    }
}

/// <summary>What both tables have in common.</summary>
internal abstract class StoredEvent
{
    /// <summary>These are CAP's words (<c>StatusName</c>).</summary>
    public const string Waiting = "Scheduled";
    public const string Failed = "Failed";
    public const string Done = "Succeeded";

    /// <summary>Ours, for an event that nobody can read. CAP doesn't know this word, so it leaves these alone and doesn't delete them.</summary>
    public const string SetAside = "SetAside";

    public required long Id { get; init; }

    public required string Version { get; init; }

    /// <summary>The topic.</summary>
    public required string Name { get; init; }

    /// <summary>The event, with a few things that CAP adds. If something went wrong, that is in here too, so it must say nothing about a person (<see cref="KeepErrorsShort"/>).</summary>
    public required string? Content { get; init; }

    /// <summary>How often it was tried.</summary>
    public required int Retries { get; init; }

    /// <summary>By the clock of the server that saved it, without a time zone.</summary>
    public required DateTime Added { get; init; }

    /// <summary>When it is deleted. Nothing is deleted as long as it waits.</summary>
    public required DateTime? ExpiresAt { get; init; }

    public required string StatusName { get; init; }

    protected static void ConfigureAll<TEvent>(EntityTypeBuilder<TEvent> builder, string table)
        where TEvent : StoredEvent
    {
        builder.ToTable(table);
        builder.Property(one => one.Id).HasColumnName(nameof(Id)).ValueGeneratedNever();
        builder.Property(one => one.Version).HasColumnName(nameof(Version)).HasMaxLength(20);
        builder.Property(one => one.Name).HasColumnName(nameof(Name)).HasMaxLength(200);
        builder.Property(one => one.Content).HasColumnName(nameof(Content));
        builder.Property(one => one.Retries).HasColumnName(nameof(Retries));
        builder.Property(one => one.Added).HasColumnName(nameof(Added)).HasColumnType("timestamp without time zone");
        builder.Property(one => one.ExpiresAt).HasColumnName(nameof(ExpiresAt)).HasColumnType("timestamp without time zone");
        builder.Property(one => one.StatusName).HasColumnName(nameof(StatusName)).HasMaxLength(50);
        // The worker looks for those that wait every second, and counts all that aren't done. Most are. The other index is for deleting old ones.
        builder.HasIndex(one => one.Added).HasFilter($"\"{nameof(StatusName)}\" in ('{Failed}', '{Waiting}', '{SetAside}')").HasDatabaseName($"ix_{table}_waiting");
        builder.HasIndex(one => one.ExpiresAt);
    }
}

internal sealed class SavedEvent : StoredEvent
{
    internal sealed class Configuration : IEntityTypeConfiguration<SavedEvent>
    {
        public void Configure(EntityTypeBuilder<SavedEvent> builder) => ConfigureAll(builder, "published");
    }
}

internal sealed class ReceivedEvent : StoredEvent
{
    /// <summary>Who has to do something with it. Each group gets every event.</summary>
    public required string? Group { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<ReceivedEvent>
    {
        public void Configure(EntityTypeBuilder<ReceivedEvent> builder)
        {
            ConfigureAll(builder, "received");
            builder.Property(one => one.Group).HasColumnName(nameof(Group)).HasMaxLength(200);
        }
    }
}
