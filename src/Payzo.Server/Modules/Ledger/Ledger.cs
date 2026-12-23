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
        if (transaction.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An entry belongs into the transaction of its step.");
        }

        // Two steps of one payment at the same moment wait here for each other, so each knows what the other one did. If that
        // ever failed, the database would refuse the second one: both would follow the same entry.
        await transaction.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({$"ledger/{payment.Id}"}, 0))", cancellationToken);
        var past = await transaction.SqlQuery<PastEntry>($"select number, step, amount from ledger.entries where payment_id = {payment.Id} order by number").ToListAsync(cancellationToken);
        var before = SoFar.Of(payment, past);
        if (step is LedgerStep.Settled && before.HasLeft)
        {
            return false;
        }

        var (id, lines, amount) = (Guid.CreateVersion7(), EntryLines.Of(payment, step, before), EntryLines.AmountOf(payment, step, before));
        var (bank, reference) = step switch
        {
            LedgerStep.CameBack back => (payment.PayerBank, back.BankReference),
            LedgerStep.LeftAgain again => (payment.RecipientBank, again.BankReference),
            _ => ((string?)null, (string?)null),
        };
        await transaction.ExecuteSqlAsync(
            $"""
            insert into ledger.entries (id, payment_id, follows, step, amount, line_count, bank, bank_reference, at)
            values ({id}, {payment.Id}, {past.LastOrDefault()?.Number}, {step.Name}, {amount}, {(short)lines.Count}, {bank}, {reference}, {time.GetUtcNow()})
            """,
            cancellationToken);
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
        return true;
    }
}
