using BankGateway.CoreSystem;
using BankGateway.Database;
using BankGateway.Linking;
using BankMessages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BankGateway.Messages;

/// <summary>What a bank says about a payment. Both parts are from the same moment.</summary>
/// <param name="Status">From ISO's list of what became of a payment. Null if this is only the recipient's bank: it can't know.</param>
/// <param name="Reason">Only for a refusal. Why money came back is with the line.</param>
internal sealed record PaymentStanding(PaymentInstruction Payment, string? Status, string? Reason, Booking? Booking);

/// <summary>
/// Carries out what partners order, each payment once, and says how it stands. docs/adr/0004-bank-connection.md has seven
/// rules that partners rely on. The gateway keeps four of them by itself: it writes an order down before it does anything
/// with it, nothing that has run out is started, it forgets no payment, and what is refused stays refused. The core system
/// keeps the others: a reference moves money once, and each line has a name that never changes.
/// </summary>
/// <remarks>
/// <para>
/// A core system can be slow. An order can wait in its queue long after the gateway or the partner has given up on the call,
/// and still be carried out. So each thing that the gateway must not forget is committed before it calls, no transaction is
/// open while it waits, and nothing is called refused as long as an order can still be waiting somewhere.
/// </para>
/// <para>Several requests about one payment run side by side here. Each change is one statement that says what it expects.</para>
/// </remarks>
internal sealed partial class PaymentOrders(GatewayDbContext database, IDataProtectionProvider protection, TimeProvider time, ILogger<PaymentOrders> logger)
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

    /// <summary>Takes an order, and carries it out if it has no ending yet and hasn't run out.</summary>
    /// <param name="partner">Who sent it.</param>
    /// <param name="payment">What it says.</param>
    /// <param name="link">The link of the person who pays. Null if it has ended. Then only what is known already gets an answer.</param>
    /// <param name="core">The core system of the payer's bank.</param>
    /// <param name="countsUntil">When this message runs out.</param>
    /// <param name="isTold">Whether the partner wants to hear by itself what happens to it.</param>
    /// <returns>Null if the link has ended, and the payment is new.</returns>
    public async Task<PaymentStanding?> TakeAsync(
        string partner, PaymentInstruction payment, LinkAtBank? link, ICoreSystem core, DateTimeOffset countsUntil, bool isTold, CancellationToken cancellationToken)
    {
        if (link is not null)
        {
            var now = time.GetUtcNow();
            // First of all. From now on, the answer to "do you know it?" is yes.
            await database.Database.ExecuteSqlAsync(
                $"""
                insert into gateway.payment_orders (partner, reference, instruction, counts_until, received_at, look_at)
                values ({partner}, {payment.EndToEndId}, {PaymentOrder.Protect(protection, partner, payment)}, {countsUntil}, {now}, {(isTold ? now : null)})
                on conflict do nothing
                """,
                cancellationToken);
        }

        if (await ReadAsync(partner, payment.EndToEndId, cancellationToken) is not { } order)
        {
            return null;
        }

        var known = order.Open(protection);
        if (!known.IsSameAs(payment))
        {
            return new(payment, "RJCT", ReferenceNotUnique, Booking: null); // this says nothing about the first one
        }

        if (link is not null && await BeginAsync(partner, payment.EndToEndId, countsUntil, cancellationToken))
        {
            // If this throws, or whoever asked hangs up, the order may still be waiting in the core system. Then the call stays
            // open, and only the time ends the payment.
            var answer = await core.BookAsync(
                new(partner, payment.EndToEndId, link.Link, payment.ToBank, payment.ToAccount, payment.Amount, payment.Currency, NotAfter: countsUntil), cancellationToken);
            await EndAsync(partner, payment.EndToEndId, isBooked: answer.Outcome == BookingOutcome.Booked, answer.Outcome switch
            {
                BookingOutcome.Booked => null, // the books say so too
                BookingOutcome.NotEnoughMoney => NotEnoughMoney,
                BookingOutcome.OverLimit => OverLimit,
                BookingOutcome.UnknownAccount => NoSuchAccount,
                BookingOutcome.TooLate => null, // another message about it may still count
                BookingOutcome.ReferenceTaken => ReferenceNotUnique,
                _ => throw new InvalidOperationException($"The core system answered {answer.Outcome}."),
            });
        }

        return await StandingAsync(partner, known, core, cancellationToken);
    }

    /// <summary>How a payment of this partner stands at its payer's bank, and what is booked there or at the recipient's.</summary>
    /// <param name="coreOf">Finds the core system of a bank.</param>
    /// <returns>
    /// Null if this partner never sent a payment with exactly these references that has to do with this bank. Whether another
    /// partner did, it doesn't learn.
    /// </returns>
    public async Task<PaymentStanding?> FindAsync(string partner, PaymentQuestion question, Func<string, ICoreSystem> coreOf, CancellationToken cancellationToken)
    {
        if (await ReadAsync(partner, question.EndToEndId, cancellationToken) is not { } order)
        {
            return null;
        }

        var payment = order.Open(protection);
        if (payment.Uetr != question.Uetr || (payment.FromBank != question.Bank && payment.ToBank != question.Bank))
        {
            return null;
        }

        var core = coreOf(question.Bank);
        if (payment.FromBank == question.Bank)
        {
            return await StandingAsync(partner, payment, core, cancellationToken);
        }

        var booking = await core.FindBookingAsync(partner, payment.EndToEndId, cancellationToken);
        return new(payment, Status: null, Reason: null, IsOf(payment, booking) ? booking : null);
    }

    /// <summary>
    /// What is in the books decides, also if the gateway stopped before it could write anything down. Read in this order: what
    /// the gateway knows, the time, and then the books. So if they are empty when all time is over, they stay empty.
    /// </summary>
    /// <param name="core">The core system of the payer's bank.</param>
    private async Task<PaymentStanding> StandingAsync(string partner, PaymentInstruction payment, ICoreSystem core, CancellationToken cancellationToken)
    {
        var order = (await ReadAsync(partner, payment.EndToEndId, cancellationToken))!;
        var isOver = !order.WasBooked && time.GetUtcNow() > order.CountsUntil + CoreSystemNeeds;
        var booking = await core.FindBookingAsync(partner, payment.EndToEndId, cancellationToken);
        if (booking is not null && !IsOf(payment, booking))
        {
            // Two payments under one name. The partner hears no word about the other one, and this isn't a refusal.
            NotThisPayment(partner, payment.Uetr);
            return new(payment, "RJCT", ReferenceNotUnique, Booking: null);
        }

        if (booking is not null)
        {
            var hasArrived = booking.HasArrived;
            var cameBack = !hasArrived && booking.Returns.Sum(back => back.Amount) == booking.Amount;
            if (!order.WasBooked || (!order.HasArrived && !order.CameBack && (hasArrived || cameBack)))
            {
                // Whichever of the two endings comes first is final. So this answers what is written down then, and not what it has just seen.
                await database.PaymentOrders.Where(one => one.Partner == partner && one.Reference == order.Reference)
                    .ExecuteUpdateAsync(
                        one => one.SetProperty(it => it.WasBooked, true)
                            .SetProperty(it => it.HasArrived, it => it.HasArrived || (hasArrived && !it.CameBack))
                            .SetProperty(it => it.CameBack, it => it.CameBack || (cameBack && !it.HasArrived)),
                        CancellationToken.None);
                order = (await ReadAsync(partner, payment.EndToEndId, cancellationToken))!;
            }
        }

        if (order.Refusal is null && booking is null && isOver)
        {
            // Unless a message came meanwhile that counts for longer, or somebody else has seen it in the books.
            order = await database.PaymentOrders
                .Where(one => one.Partner == partner && one.Reference == order.Reference && one.Refusal == null && !one.WasBooked && one.CountsUntil == order.CountsUntil)
                .ExecuteUpdateAsync(one => one.SetProperty(it => it.Refusal, RanOut), CancellationToken.None) == 1
                ? order with { Refusal = RanOut }
                : (await ReadAsync(partner, payment.EndToEndId, cancellationToken))!;
        }

        if (order.Refusal is { } reason)
        {
            if (booking is not null)
            {
                BookedAllTheSame(partner, payment.Uetr); // the partner sees the line, so nobody believes the refusal
            }

            return new(payment, "RJCT", reason, booking);
        }

        // Once it was there, that stays so, also when it has come back since, or when the core system has forgotten the line.
        if (order.HasArrived)
        {
            return new(payment, "ACCC", Reason: null, booking);
        }

        // It never got there, and all of it is back, which stays so just as well. The lines say why: ISO has a list of its own for that,
        // where some of the same codes mean something else.
        if (order.CameBack)
        {
            return new(payment, "RJCT", Reason: null, booking);
        }

        return new(payment, booking is not null || order.WasBooked ? "ACSC" : "PDNG", Reason: null, booking);
    }

    /// <summary>
    /// Written down before each call to the core system: how long the order counts now, and that somebody waits for an answer.
    /// It has to be there also if the call never comes back.
    /// </summary>
    /// <returns>False if the payment is booked or refused. Then nothing is sent to the core system any more.</returns>
    private async Task<bool> BeginAsync(string partner, string reference, DateTimeOffset countsUntil, CancellationToken cancellationToken) =>
        await database.PaymentOrders.Where(one => one.Partner == partner && one.Reference == reference && one.Refusal == null && !one.WasBooked)
            .ExecuteUpdateAsync(
                one => one.SetProperty(it => it.CountsUntil, it => it.CountsUntil > countsUntil ? it.CountsUntil : countsUntil).SetProperty(it => it.OpenCalls, it => it.OpenCalls + 1),
                cancellationToken) == 1;

    /// <summary>Written down when the core system has answered. The partner may have hung up by then, and it counts all the same.</summary>
    /// <param name="refusal">
    /// Why it wasn't carried out. That is final only if this was the last open call: the same order can wait in the core
    /// system a second time, and there may be enough money when its turn comes.
    /// </param>
    private Task<int> EndAsync(string partner, string reference, bool isBooked, string? refusal) =>
        database.PaymentOrders.Where(one => one.Partner == partner && one.Reference == reference)
            .ExecuteUpdateAsync(
                one => one.SetProperty(it => it.Refusal, it => it.Refusal ?? (it.OpenCalls == 1 && !it.WasBooked ? refusal : null)).SetProperty(it => it.OpenCalls, it => it.OpenCalls - 1)
                    .SetProperty(it => it.WasBooked, it => it.WasBooked || isBooked),
                CancellationToken.None);

    private Task<PaymentOrder?> ReadAsync(string partner, string reference, CancellationToken cancellationToken) =>
        database.PaymentOrders.AsNoTracking().SingleOrDefaultAsync(one => one.Partner == partner && one.Reference == reference, cancellationToken);

    /// <summary>Whether a booking is really this payment, and not only under its name.</summary>
    private static bool IsOf(PaymentInstruction payment, Booking? booking) =>
        booking is not null
        && (booking.FromBank, booking.FromAccount, booking.ToBank, booking.ToAccount, booking.Amount, booking.Currency)
            == (payment.FromBank, payment.FromAccount, payment.ToBank, payment.ToAccount, payment.Amount, payment.Currency);

    [LoggerMessage(LogLevel.Error, "The core system has another payment under the reference of payment {Uetr} from partner {Partner}. Somebody has to look at both.")]
    private partial void NotThisPayment(string partner, Guid uetr);

    [LoggerMessage(LogLevel.Error, "Payment {Uetr} from partner {Partner} was refused, and is booked all the same. The core system booked it after its time.")]
    private partial void BookedAllTheSame(string partner, Guid uetr);
}
