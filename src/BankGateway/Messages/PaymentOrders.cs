using BankGateway.CoreSystem;
using BankGateway.Database;
using BankGateway.Linking;
using BankMessages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BankGateway.Messages;

/// <summary>What a bank says about a payment. Both parts are from the same moment.</summary>
/// <param name="Status">From ISO's list of what became of a payment. Null if this is only the recipient's bank: it can't know.</param>
/// <param name="Reason">Only for a refusal.</param>
internal sealed record PaymentStanding(PaymentInstruction Payment, string? Status, string? Reason, Booking? Booking);

/// <summary>
/// Carries out what partners order, each payment once, and says how it stands. docs/adr/0004-bank-connection.md has seven
/// rules that partners rely on. The gateway keeps four of them by itself: it writes an order down before it does anything
/// with it, nothing that has run out is started, it forgets no payment, and what is refused stays refused. The core system
/// keeps the others: a reference moves money once, and each line has a name that never changes.
/// </summary>
internal sealed class PaymentOrders(GatewayDbContext database, IDataProtectionProvider protection, TimeProvider time)
{
    /// <summary>
    /// How long the core system may still be busy with an order that has run out. It looks at the time before it books, and
    /// this is for everything after that.
    /// </summary>
    private static readonly TimeSpan CoreSystemNeeds = TimeSpan.FromMinutes(1);

    // Reasons from ISO's list (external code set, status reason).
    private const string NotEnoughMoney = "AM04";
    private const string OverLimit = "AM14";
    private const string NoSuchAccount = "AC03";
    private const string RanOut = "TM01";
    private const string ReferenceNotUnique = "DU04";

    /// <summary>Takes an order, and carries it out if this is the first time and it hasn't run out.</summary>
    /// <param name="partner">Who sent it.</param>
    /// <param name="payment">What it says.</param>
    /// <param name="link">The link of the person who pays. Null if it has ended. Then only what is known already gets an answer.</param>
    /// <param name="core">The core system of the payer's bank.</param>
    /// <param name="countsUntil">When this message runs out.</param>
    /// <returns>Null if the link has ended, and the payment is new.</returns>
    public async Task<PaymentStanding?> TakeAsync(
        string partner, PaymentInstruction payment, LinkAtBank? link, ICoreSystem core, DateTimeOffset countsUntil, CancellationToken cancellationToken)
    {
        if (link is not null)
        {
            // First of all. From now on, the answer to "do you know it?" is yes.
            await database.Database.ExecuteSqlAsync(
                $"""
                insert into gateway.payment_orders (partner, reference, instruction, counts_until, received_at)
                values ({partner}, {payment.EndToEndId}, {PaymentOrder.Protect(protection, partner, payment)}, {countsUntil}, {time.GetUtcNow()})
                on conflict do nothing
                """,
                cancellationToken);
        }

        // Whoever comes with the same payment at the same moment waits here, and then finds what became of it.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await FindLockedAsync(partner, payment.EndToEndId, cancellationToken) is not { } order)
        {
            return null;
        }

        var known = order.Open(protection);
        if (!known.IsSameAs(payment))
        {
            return new(payment, "RJCT", ReferenceNotUnique, Booking: null); // this says nothing about the first one
        }

        if (link is not null && order.Refusal is null)
        {
            order = await SetAsync(order, countsUntil > order.CountsUntil ? countsUntil : order.CountsUntil, refusal: null, cancellationToken);
            var answer = await core.BookAsync(
                new(payment.EndToEndId, link.Link, payment.ToBank, payment.ToAccount, payment.Amount, payment.Currency, NotAfter: countsUntil), cancellationToken);
            var refusal = answer.Outcome switch
            {
                BookingOutcome.Booked => null,
                BookingOutcome.NotEnoughMoney => NotEnoughMoney,
                BookingOutcome.OverLimit => OverLimit,
                BookingOutcome.UnknownAccount => NoSuchAccount,
                BookingOutcome.TooLate => null, // another message about it may still count
                BookingOutcome.ReferenceTaken => ReferenceNotUnique,
                _ => throw new InvalidOperationException($"The core system answered {answer.Outcome}."),
            };
            if (refusal is not null)
            {
                order = await SetAsync(order, order.CountsUntil, refusal, cancellationToken);
            }
        }

        var standing = await StandingAsync(order, known, core, cancellationToken);
        await transaction.CommitAsync(CancellationToken.None); // what the core system did is done
        return standing;
    }

    /// <summary>How a payment of this partner stands at its payer's bank, and what is booked there or at the recipient's.</summary>
    /// <param name="coreOf">Finds the core system of a bank.</param>
    /// <returns>
    /// Null if this partner never sent a payment with exactly these references that has to do with this bank. Whether another
    /// partner did, it doesn't learn.
    /// </returns>
    public async Task<PaymentStanding?> FindAsync(string partner, PaymentQuestion question, Func<string, ICoreSystem> coreOf, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await FindLockedAsync(partner, question.EndToEndId, cancellationToken) is not { } order)
        {
            return null;
        }

        var payment = order.Open(protection);
        if (payment.Uetr != question.Uetr || (payment.FromBank != question.Bank && payment.ToBank != question.Bank))
        {
            return null;
        }

        var core = coreOf(question.Bank);
        var standing = payment.FromBank == question.Bank
            ? await StandingAsync(order, payment, core, cancellationToken)
            : new(payment, Status: null, Reason: null, await core.FindBookingAsync(order.Reference, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return standing;
    }

    /// <param name="order">Locked, so that nobody carries it out meanwhile.</param>
    /// <param name="payment">What is in it.</param>
    /// <param name="core">The core system of the payer's bank.</param>
    private async Task<PaymentStanding> StandingAsync(PaymentOrder order, PaymentInstruction payment, ICoreSystem core, CancellationToken cancellationToken)
    {
        // What is in the books decides, also if the gateway stopped before it could write anything down.
        if (order.Refusal is null && await core.FindBookingAsync(order.Reference, cancellationToken) is { } booking)
        {
            // The pretend banks book both sides at once, so what has left has also arrived.
            return new(payment, "ACCC", Reason: null, booking);
        }

        if (order.Refusal is null && time.GetUtcNow() > order.CountsUntil + CoreSystemNeeds)
        {
            order = await SetAsync(order, order.CountsUntil, RanOut, cancellationToken);
        }

        return order.Refusal is { } reason ? new(payment, "RJCT", reason, Booking: null) : new(payment, "PDNG", Reason: null, Booking: null);
    }

    private Task<PaymentOrder?> FindLockedAsync(string partner, string reference, CancellationToken cancellationToken) =>
        database.PaymentOrders.FromSql($"select * from gateway.payment_orders where partner = {partner} and reference = {reference} for update")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    private async Task<PaymentOrder> SetAsync(PaymentOrder order, DateTimeOffset countsUntil, string? refusal, CancellationToken cancellationToken)
    {
        await database.PaymentOrders.Where(one => one.Partner == order.Partner && one.Reference == order.Reference)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.CountsUntil, countsUntil).SetProperty(it => it.Refusal, refusal), cancellationToken);
        return new()
        {
            Partner = order.Partner,
            Reference = order.Reference,
            Instruction = order.Instruction,
            CountsUntil = countsUntil,
            Refusal = refusal,
            ReceivedAt = order.ReceivedAt,
        };
    }
}
