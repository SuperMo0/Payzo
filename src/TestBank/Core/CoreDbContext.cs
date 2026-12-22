using Microsoft.EntityFrameworkCore;

namespace TestBank.Core;

/// <summary>The books of the pretend banks, as the bank's own programs use them: people, accounts, bookings and links.</summary>
internal class CoreDbContext : DbContext
{
    public const string Schema = "core";

    public CoreDbContext(DbContextOptions<CoreDbContext> options)
        : base(options)
    {
    }

    protected CoreDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<BankCustomer> People => Set<BankCustomer>();

    public DbSet<BankAccount> Accounts => Set<BankAccount>();

    public DbSet<AccountLink> Links => Set<AccountLink>();

    public DbSet<BookedLine> Bookings => Set<BookedLine>();

    public DbSet<DailyLimit> DailyLimits => Set<DailyLimit>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        var person = modelBuilder.Entity<BankCustomer>().ToTable("people");
        person.Property(one => one.Id).ValueGeneratedNever();
        person.HasIndex(one => new { one.Bank, one.PhoneNumber }).IsUnique();
        person.HasIndex(one => one.PhoneNumber);

        var account = modelBuilder.Entity<BankAccount>().ToTable("accounts");
        account.HasKey(one => new { one.Bank, one.Number });
        account.HasOne<BankCustomer>().WithMany().HasForeignKey(one => one.PersonId).OnDelete(DeleteBehavior.Restrict);

        var link = modelBuilder.Entity<AccountLink>().ToTable("links");
        link.Property(one => one.Id).ValueGeneratedNever();
        link.HasOne<BankAccount>().WithMany().HasForeignKey(one => new { one.Bank, one.AccountNumber }).OnDelete(DeleteBehavior.Restrict);

        var booking = modelBuilder.Entity<BookedLine>().ToTable("bookings", table => table.HasCheckConstraint("ck_bookings_amount", "amount > 0"));
        booking.Property(one => one.Id).ValueGeneratedNever();
        booking.Property(one => one.Reference).HasMaxLength(35);
        booking.Property(one => one.Amount).HasPrecision(18, 2);
        booking.Property(one => one.NotedAt).HasDefaultValueSql("clock_timestamp()");
        booking.HasIndex(one => new { one.Bank, one.Partner, one.Reference }).IsUnique();
        booking.HasIndex(one => new { one.Bank, one.BookedAt });
        booking.HasIndex(one => new { one.ToBank, one.Partner, one.Reference });
        booking.HasIndex(one => new { one.Bank, one.NotedAt });
        booking.HasOne<BankAccount>().WithMany().HasForeignKey(one => new { one.Bank, one.FromAccount }).OnDelete(DeleteBehavior.Restrict);
        booking.HasOne<BankAccount>().WithMany().HasForeignKey(one => new { one.ToBank, one.ToAccount }).OnDelete(DeleteBehavior.Restrict);

        var limit = modelBuilder.Entity<DailyLimit>().ToTable("daily_limits");
        limit.HasKey(one => one.Bank);
        limit.Property(one => one.ForAccount).HasPrecision(18, 2);
        limit.Property(one => one.ForAll).HasPrecision(18, 2);
    }
}

/// <summary>
/// The same books, opened as the gateway's user. PostgreSQL shows this user only accounts that a customer has linked, and
/// lets it make no links. So a gateway that somebody took over can't reach the rest.
/// </summary>
internal sealed class CoreForGatewayDbContext(DbContextOptions<CoreForGatewayDbContext> options) : CoreDbContext(options);

/// <summary>A customer of a bank. The same phone number at another bank is another row, as in real life.</summary>
internal sealed class BankCustomer
{
    public required Guid Id { get; init; }

    public required string Bank { get; init; }

    public required string Name { get; init; }

    public required string PhoneNumber { get; init; }

    public required DateOnly? BornOn { get; init; }
}

internal sealed class BankAccount
{
    public required string Bank { get; init; }

    public required string Number { get; init; }

    /// <summary>Null for the bank's own account, where test money comes from. Only that one can go below zero.</summary>
    public required Guid? PersonId { get; init; }

    public required DateTimeOffset OpenedAt { get; init; }
}

/// <summary>Says that a customer chose this account for a partner's app, on the bank's own page.</summary>
internal sealed class AccountLink
{
    /// <summary>Random, so nobody can guess one.</summary>
    public required Guid Id { get; init; }

    public required string Bank { get; init; }

    public required string AccountNumber { get; init; }

    public required DateTimeOffset MadeAt { get; init; }
}

/// <summary>
/// Money that moved from one account to another. A balance is what all of them add up to. The other account can be at another
/// pretend bank: they share these books, so the money leaves the one and arrives at the other in the same moment.
/// </summary>
internal sealed class BookedLine
{
    /// <summary>It is also the bank's reference for the line in the payer's account.</summary>
    public required Guid Id { get; init; }

    /// <summary>The reference for the line in the recipient's account. Two banks never have the same one.</summary>
    public required Guid ArrivalId { get; init; }

    /// <summary>The bank of the payer.</summary>
    public required string Bank { get; init; }

    public required string ToBank { get; init; }

    /// <summary>Which of the gateway's partners ordered it. Empty for what the bank did by itself.</summary>
    public required string Partner { get; init; }

    /// <summary>What the partner calls it. Another one can use the same for something else.</summary>
    public required string Reference { get; init; }

    public required string FromAccount { get; init; }

    public required string ToAccount { get; init; }

    public required decimal Amount { get; init; }

    /// <summary>Whether the gateway asked for it.</summary>
    public required bool IsFromGateway { get; init; }

    public required DateTimeOffset BookedAt { get; init; }

    /// <summary>
    /// When the database wrote it down, by its own clock. The daily limits count with it, because whoever has taken over the
    /// gateway could say anything about <see cref="BookedAt"/>.
    /// </summary>
    public DateTimeOffset NotedAt { get; init; }
}

/// <summary>
/// What a bank lets its gateway move in one day. The database itself keeps to it, and the gateway's user can't even read this.
/// </summary>
internal sealed class DailyLimit
{
    public required string Bank { get; init; }

    /// <summary>From one account, in lira.</summary>
    public required decimal ForAccount { get; init; }

    /// <summary>From all accounts of the bank together.</summary>
    public required decimal ForAll { get; init; }
}
