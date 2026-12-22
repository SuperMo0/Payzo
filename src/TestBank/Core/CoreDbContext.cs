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
        booking.HasIndex(one => new { one.Bank, one.Reference }).IsUnique();
        booking.HasIndex(one => new { one.Bank, one.BookedAt });
        booking.HasOne<BankAccount>().WithMany().HasForeignKey(one => new { one.Bank, one.FromAccount }).OnDelete(DeleteBehavior.Restrict);
        booking.HasOne<BankAccount>().WithMany().HasForeignKey(one => new { one.Bank, one.ToAccount }).OnDelete(DeleteBehavior.Restrict);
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

/// <summary>Money that moved from one account to another. A balance is what all of them add up to.</summary>
internal sealed class BookedLine
{
    public required Guid Id { get; init; }

    public required string Bank { get; init; }

    public required string Reference { get; init; }

    public required string FromAccount { get; init; }

    public required string ToAccount { get; init; }

    public required decimal Amount { get; init; }

    /// <summary>Whether the gateway asked for it.</summary>
    public required bool IsFromGateway { get; init; }

    public required DateTimeOffset BookedAt { get; init; }
}
