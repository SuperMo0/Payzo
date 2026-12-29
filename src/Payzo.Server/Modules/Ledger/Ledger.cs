using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Ledger.Contracts;

namespace Payzo.Server.Modules.Ledger;

/// <summary>
/// Writes entries. It uses the transaction of whoever takes the step, so the entry is saved together with everything else or
/// not at all.
/// </summary>
internal sealed class Ledger(IAuditLog audit, TimeProvider time) : ILedger
{
    public async Task<bool> AddAsync(DatabaseFacade transaction, LedgerPayment payment, LedgerStep step, AuditActor who, CancellationToken cancellationToken)
    {
        await TakeTurnAsync(transaction, payment.Id, cancellationToken);
        var past = await ReadAsync(transaction, payment.Id, cancellationToken);
        if (step is LedgerStep.Settled && SoFar.Of(payment, past).HasLeft)
        {
            return false;
        }

        await WriteAsync(transaction, payment, step, past, who, cancellationToken);
        return true;
    }

    public async Task<MovedMoney> AddMovedAsync(
        DatabaseFacade transaction, LedgerPayment payment, IReadOnlyList<LedgerStep.Moved> moves, AuditActor who, CancellationToken cancellationToken)
    {
        await TakeTurnAsync(transaction, payment.Id, cancellationToken);
        var past = await ReadAsync(transaction, payment.Id, cancellationToken);
        var (added, doNotFit, tooEarly) = (new List<LedgerStep.Moved>(), new List<LedgerStep.Moved>(), new List<LedgerStep.Moved>());
        foreach (var move in moves.OrderBy(move => move is LedgerStep.LeftAgain)) // it keeps the order of each bank
        {
            if (await FindAsync(transaction, payment, move, cancellationToken) is { } there)
            {
                if ((there.PaymentId, there.Amount, there.Step == "left-again") != (payment.Id, move.Amount, move is LedgerStep.LeftAgain))
                {
                    doNotFit.Add(move);
                }

                continue;
            }

            switch (EntryLines.FitOf(move, SoFar.Of(payment, past)))
            {
                case Fit.Now:
                    past.Add(await WriteAsync(transaction, payment, move, past, who, cancellationToken));
                    added.Add(move);
                    break;
                case Fit.NotYet:
                    tooEarly.Add(move);
                    break;
                default:
                    doNotFit.Add(move);
                    break;
            }
        }

        return new(added, doNotFit, tooEarly, SoFar.Of(payment, past).WaitsSince(past));
    }

    /// <summary>
    /// Two steps of one payment at the same moment wait here for each other, so each knows what the other one did. If that ever failed, the database would
    /// refuse the second one: both would follow the same entry.
    /// </summary>
    private static async Task TakeTurnAsync(DatabaseFacade transaction, Guid payment, CancellationToken cancellationToken)
    {
        if (transaction.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An entry belongs into the transaction of its step.");
        }

        await transaction.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({$"ledger/{payment}"}, 0))", cancellationToken);
    }

    private static Task<List<PastEntry>> ReadAsync(DatabaseFacade transaction, Guid payment, CancellationToken cancellationToken) =>
        transaction.SqlQuery<PastEntry>($"select number, step, amount, at from ledger.entries where payment_id = {payment} order by number").ToListAsync(cancellationToken);

    /// <returns>What is booked under this reference of the bank already, also if that is another payment.</returns>
    private static async Task<BookedMove?> FindAsync(DatabaseFacade transaction, LedgerPayment payment, LedgerStep.Moved move, CancellationToken cancellationToken)
    {
        var (bank, reference) = PlaceOf(payment, move);
        return (await transaction.SqlQuery<BookedMove>($"select payment_id, step, amount from ledger.entries where bank = {bank} and bank_reference = {reference}").ToListAsync(cancellationToken))
            .SingleOrDefault();
    }

    /// <summary>Which bank says that the money has moved, and what it calls that.</summary>
    private static (string? Bank, string? Reference) PlaceOf(LedgerPayment payment, LedgerStep step) => step switch
    {
        LedgerStep.CameBack back => (payment.PayerBank, back.BankReference),
        LedgerStep.LeftAgain again => (payment.RecipientBank, again.BankReference),
        _ => (null, null),
    };

    private async Task<PastEntry> WriteAsync(
        DatabaseFacade transaction, LedgerPayment payment, LedgerStep step, List<PastEntry> past, AuditActor who, CancellationToken cancellationToken)
    {
        var before = SoFar.Of(payment, past);
        var (id, lines, amount) = (Guid.CreateVersion7(), EntryLines.Of(payment, step, before), EntryLines.AmountOf(payment, step, before));
        var (bank, reference) = PlaceOf(payment, step);
        var written = await transaction.SqlQuery<PastEntry>(
            $"""
            insert into ledger.entries (id, payment_id, follows, step, amount, line_count, bank, bank_reference, at)
            values ({id}, {payment.Id}, {past.LastOrDefault()?.Number}, {step.Name}, {amount}, {(short)lines.Count}, {bank}, {reference}, {time.GetUtcNow()})
            returning number, step, amount, at
            """).ToListAsync(cancellationToken);
        await transaction.ExecuteSqlAsync(
            $"""
            insert into ledger.lines (entry_id, position, account, amount, currency)
            select {id}, position, account, amount, {Entry.Currency}
            from unnest({lines.Select(line => line.Account).ToArray()}, {lines.Select(line => line.Amount).ToArray()}) with ordinality as line (account, amount, position)
            """,
            cancellationToken);
        await audit.AddAsync(
            transaction,
            new(who, payment.Id, id, new AuditDetails.LedgerEntry(
                new(step.Name), amount, [.. lines.Select(line => new AuditDetails.LedgerEntry.Line(new(line.Account), line.Amount))], reference is null ? null : new($"{bank}/{reference}"))),
            cancellationToken);
        return written.Single();
    }

    private sealed record BookedMove(Guid PaymentId, string Step, long Amount); // EF Core fills only classes
}
