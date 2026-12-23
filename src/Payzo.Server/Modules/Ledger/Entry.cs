using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Ledger;

/// <summary>
/// One entry of the ledger. The database keeps its rules, also against the owner of the tables: the migration has them.
/// </summary>
internal sealed class Entry
{
    public const string Currency = "SYP";

    public required Guid Id { get; init; }

    /// <summary>
    /// Its place among all entries, which the database gives. The id begins with a time, but within a thousandth of a second it
    /// is random, and each server has its own clock.
    /// </summary>
    public long Number { get; init; }

    public required Guid PaymentId { get; init; }

    /// <summary>
    /// The number of the payment's entry before this one, from which this one was worked out. Null only for the first. No two
    /// can follow the same one, so two steps that didn't know of each other are never both booked.
    /// </summary>
    public required long? Follows { get; init; }

    /// <summary>A <see cref="Contracts.LedgerStep.Name"/>.</summary>
    public required string Step { get; init; }

    /// <summary>Of the money that this step is about, in hundredths. The lines say what happened to it.</summary>
    public required long Amount { get; init; }

    /// <summary>How many lines it has. So nobody can leave some out, or add more to an old entry.</summary>
    public required short LineCount { get; init; }

    /// <summary>For money that moved after the end: which bank said so, and what that bank calls it.</summary>
    public required string? Bank { get; init; }

    public required string? BankReference { get; init; }

    public required DateTimeOffset At { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Entry>
    {
        public void Configure(EntityTypeBuilder<Entry> builder)
        {
            builder.ToTable("entries", table =>
            {
                table.HasCheckConstraint("ck_entries_step",
                    "step in ('sending', 'settled', 'completed', 'refused', 'returned', 'stopped', 'arrived', 'came-back', 'came-back-whole', 'left-again')");
                table.HasCheckConstraint("ck_entries_follows", "(follows is null) = (step = 'sending')");
                // SQL can choose a number after all ("overriding system value"), and then an entry could follow itself.
                table.HasCheckConstraint("ck_entries_follows_earlier", "follows < number");
                table.HasCheckConstraint("ck_entries_amount", "amount >= 0");
                table.HasCheckConstraint("ck_entries_line_count", "line_count >= 2");
                table.HasCheckConstraint("ck_entries_bank_reference",
                    "(step in ('came-back', 'came-back-whole', 'left-again')) = (bank is not null and bank_reference is not null)");
            });
            builder.Property(entry => entry.Id).ValueGeneratedNever();
            builder.Property(entry => entry.Number).UseIdentityAlwaysColumn();
            builder.HasIndex(entry => entry.Number).IsUnique();
            builder.HasAlternateKey(entry => new { entry.PaymentId, entry.Number });
            builder.HasOne<Entry>().WithMany().HasForeignKey(entry => new { entry.PaymentId, entry.Follows }).HasPrincipalKey(entry => new { entry.PaymentId, entry.Number }).OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(entry => new { entry.PaymentId, entry.Follows }).IsUnique();

            // Each once for a payment. The third one also makes sure that money that has left was never "refused".
            builder.HasIndex(entry => entry.PaymentId, "ix_entries_one_sending").HasDatabaseName("ix_entries_one_sending").IsUnique().HasFilter("step = 'sending'");
            builder.HasIndex(entry => entry.PaymentId, "ix_entries_one_ending").HasDatabaseName("ix_entries_one_ending").IsUnique().HasFilter("step in ('completed', 'refused', 'returned', 'stopped')");
            builder.HasIndex(entry => entry.PaymentId, "ix_entries_settled_or_refused").HasDatabaseName("ix_entries_settled_or_refused").IsUnique().HasFilter("step in ('settled', 'refused')");
            builder.HasIndex(entry => entry.PaymentId, "ix_entries_one_arrival").HasDatabaseName("ix_entries_one_arrival").IsUnique().HasFilter("step = 'arrived'");
            builder.HasIndex(entry => new { entry.Bank, entry.BankReference }).IsUnique();
        }
    }
}

internal sealed class Line
{
    public required Guid EntryId { get; init; }

    public required short Position { get; init; }

    public required string Account { get; init; }

    /// <summary>In hundredths of a lira. Plus is into the account, minus is out of it.</summary>
    public required long Amount { get; init; }

    public required string Currency { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Line>
    {
        public void Configure(EntityTypeBuilder<Line> builder)
        {
            builder.ToTable("lines", table =>
            {
                table.HasCheckConstraint("ck_lines_account",
                    "account ~ '^(bank/[a-z0-9-]+/(pending|final|missing)|shop/[0-9a-f-]{36}/owed|payzo/(earned|collected))$'");
                table.HasCheckConstraint("ck_lines_amount", "amount <> 0");
                table.HasCheckConstraint("ck_lines_currency", $"currency = '{Entry.Currency}'");
            });
            builder.HasKey(line => new { line.EntryId, line.Position });
            builder.HasOne<Entry>().WithMany().HasForeignKey(line => line.EntryId).OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(line => line.Account);
        }
    }
}
