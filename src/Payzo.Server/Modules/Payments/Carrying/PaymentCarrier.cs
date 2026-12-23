using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <summary>
/// Takes care of one payment, once: sends it if it is still time for that, asks the banks how it stands, and takes the step
/// that follows. It runs again and again until the payment has an ending. It can stop at any point and begin anew, also on
/// another copy of the server, because the bank knows each payment by its references and everything that matters is written
/// down before the next thing happens. docs/adr/0005-payments-and-ledger.md has the rules.
/// </summary>
internal sealed class PaymentCarrier(PaymentStore payments, IBankPayments banks, Seals seals, PaymentLog log, TimeProvider time)
{
    /// <summary>Longer than sending once and asking both banks can take.</summary>
    private static readonly TimeSpan LongestTurn = TimeSpan.FromSeconds(45);

    /// <summary>How far the clock of a bank may be away from ours.</summary>
    private static readonly TimeSpan ClocksDiffer = TimeSpan.FromMinutes(5);

    /// <summary>A payment without a good seal stays as it is, until people have looked at it.</summary>
    private static readonly TimeSpan LookAtBadSealAgainAfter = TimeSpan.FromDays(1);

    public async Task CarryAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await payments.TakeAsync(id, Until, cancellationToken) is not { } row)
        {
            return;
        }

        try
        {
            await CarryAsync(row, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // This copy is being stopped, for example for a new release. Another one goes on at once.
            await payments.SetNextAsync(id, time.GetUtcNow(), CancellationToken.None);
            throw;
        }

        // The person reads that we are checking also if this turn is still waiting for a bank by then: another one starts at
        // that moment. Whichever hears first takes the next step, and the other one finds that it is taken.
        DateTimeOffset Until(Payment payment)
        {
            var (now, checking) = (time.GetUtcNow(), payment.ApprovedAt + banks.TimesOf(payment.FromBank).ClearAnswerWithin);
            return payment.State == PaymentState.Sending && checking > now ? Earlier(checking, now + LongestTurn) : now + LongestTurn;
        }
    }

    private async Task CarryAsync(Payment row, CancellationToken cancellationToken)
    {
        if (await OpenAsync(row, cancellationToken) is not { } payment)
        {
            return;
        }

        var times = banks.TimesOf(row.FromBank);
        if (row.State == PaymentState.Sending && Age() >= times.ClearAnswerWithin)
        {
            // Said before anybody waits for a bank again. Then it is read once more, with its new state.
            if (!await payments.StepAsync(payment, new(PaymentState.Checking), time.GetUtcNow() + LongestTurn, cancellationToken)
                || await OpenAsync(await payments.FindAsync(row.Id, cancellationToken), cancellationToken) is not { } checking)
            {
                return;
            }

            payment = checking;
        }

        var hasHeard = row.HeardAt is not null;
        if (!hasHeard && Age() < times.SendFor)
        {
            switch (await banks.SendAsync(payment.ToOrder(), row.FromAccountId, goesOut => payments.NoteSendingAsync(row.Id, goesOut), cancellationToken))
            {
                case SendOutcome.Taken:
                    hasHeard = true;
                    await payments.NoteHeardAsync(row.Id, cancellationToken);
                    break;
                case SendOutcome.HeldBack:
                    return; // it has ended, by another copy
                case SendOutcome.NoPermission when row.SentAt is null:
                    // Nothing has ever gone out, and nothing will. So nobody has to wait for a bank to know that no money left. If
                    // another copy is sending it at this very moment, the step is void, and this turn goes on.
                    if (await payments.StepAsync(payment, new(PaymentState.Refused, PaymentReason.LinkEnded, OnlyIfUnsent: true), time.GetUtcNow(), cancellationToken))
                    {
                        return;
                    }

                    break;
                case SendOutcome.NoPermission or SendOutcome.Forbidden when row.ForbiddenAt is null:
                    await payments.NoteForbiddenAsync(row.Id, cancellationToken);
                    break;
            }
        }

        var (verdict, code, lines) = await AskAsync(payment, hasHeard, times, cancellationToken);
        var state = payment.Row.State;
        // "Not done yet" is no news in the first seconds.
        var next = verdict is not { } found || (found.State == PaymentState.Checking && state == PaymentState.Sending) ? state : found.State;
        var nextAt = time.GetUtcNow() + times.WaitAt(Age());
        if (next == PaymentState.Settled && row.LeftAt is { } left && time.GetUtcNow() - left >= times.NormalFor)
        {
            // It may stay so for good. If a bank can still say that it arrived or came back, once a day is enough.
            nextAt = time.GetUtcNow() + TimeSpan.FromDays(1);
        }

        if (next == PaymentState.Sending)
        {
            // Somebody is watching, and has to read in time that we are checking.
            nextAt = Earlier(nextAt, row.ApprovedAt + times.ClearAnswerWithin);
        }

        if (next == state)
        {
            await payments.SetNextAsync(row.Id, nextAt, cancellationToken);
        }
        else if (!await payments.StepAsync(payment, StepTo(next, verdict!.Value.Reason, code, lines, row.ApprovedAt), nextAt, cancellationToken))
        {
            return;
        }

        if (verdict?.Report is { } report)
        {
            await ReportAsync(row, report, cancellationToken);
        }

        if (!next.IsEnding() && next != PaymentState.Settled && Age() >= times.ReportAfter)
        {
            await ReportAsync(row, ReportReason.NoAnswer, cancellationToken);
        }

        TimeSpan Age() => time.GetUtcNow() - row.ApprovedAt;
    }

    /// <summary>
    /// Checks the seal, each time and before anything else. Without a good one, nothing in this row is worth anything: it isn't
    /// sent, and nobody asks about it.
    /// </summary>
    private async Task<OpenPayment?> OpenAsync(Payment row, CancellationToken cancellationToken)
    {
        if (seals.TryOpen(row, out var payment))
        {
            return payment;
        }

        await ReportAsync(row, ReportReason.BadSeal, cancellationToken);
        await payments.SetNextAsync(row.Id, time.GetUtcNow() + LookAtBadSealAgainAfter, cancellationToken);
        return null;
    }

    /// <summary>Asks the payer's bank, and the recipient's too if that can help.</summary>
    /// <param name="hasHeard">Whether the payer's bank has shown before that it knows the payment.</param>
    /// <returns>No verdict if there is no answer that counts. Then we know as much as before.</returns>
    private async Task<(Verdict? Verdict, string? Code, IReadOnlyList<LineAtBank> Lines)> AskAsync(OpenPayment payment, bool hasHeard, PaymentTimes times, CancellationToken cancellationToken)
    {
        var (row, order, askedAt) = (payment.Row, payment.ToOrder(), time.GetUtcNow());
        var reply = await banks.AskAsync(order, PaymentSide.Payer, cancellationToken);
        if (reply.DoesNotFit)
        {
            await ReportAsync(row, ReportReason.AnswerDoesNotFit, cancellationToken);
        }

        if (reply.Answer is not { } answer)
        {
            return (null, null, []);
        }

        if (!answer.IsKnown)
        {
            // The bank never had it, and by now nothing can still be on its way. But only if it never said anything else, and
            // while it still has to remember.
            var age = askedAt - row.ApprovedAt;
            var neverHadIt = !hasHeard && row.LeftAt is null && age >= times.UnknownCountsAfter && age < times.RemembersFor;
            return (neverHadIt ? new Verdict(PaymentState.Refused, row.ForbiddenAt is null ? PaymentReason.BankNotReached : PaymentReason.LinkEnded) : null, null, []);
        }

        if (!hasHeard)
        {
            await payments.NoteHeardAsync(row.Id, cancellationToken);
        }

        var verdict = Verdict.Of(row.State, row.LeftAt is not null, row.Amount, answer);
        if (!verdict.State.IsEnding() && answer.Says != BankSays.Refused && answer.Lines is not [] && banks.CanSayWhatArrived(order.To.Bank))
        {
            var there = await banks.AskAsync(order, PaymentSide.Recipient, cancellationToken);
            if (there.DoesNotFit)
            {
                await ReportAsync(row, ReportReason.AnswerDoesNotFit, cancellationToken);
            }

            if (there.Answer is { IsKnown: true } said)
            {
                verdict = Verdict.Of(row.State, row.LeftAt is not null, row.Amount, answer, said.Lines);
            }
        }

        return (verdict, answer.Code, answer.Lines);
    }

    /// <summary>A step that a bank's answer has led to, with the times from its books.</summary>
    private NextStep StepTo(PaymentState to, PaymentReason? reason, string? code, IReadOnlyList<LineAtBank> lines, DateTimeOffset approvedAt)
    {
        var now = time.GetUtcNow();
        return new(
            to, reason, code is null ? null : new(code), IsWordOfBank: true,
            // These two come from "I don't know it". Another copy can have heard more while this one was waiting for that.
            OnlyIfUnheard: reason is PaymentReason.BankNotReached or PaymentReason.LinkEnded,
            LeftAt: to is PaymentState.Settled or PaymentState.Completed or PaymentState.Returned ? Likely(lines.Where(line => line.Amount < 0).Min(line => line.BookedAt)) : null,
            BackAt: to == PaymentState.Returned ? Likely(lines.Where(line => line.Amount > 0).Max(line => line.BookedAt)) : null);

        // A bank that says no time, or one that can't be, doesn't get to tell people when something happened. We heard of it now.
        DateTimeOffset Likely(DateTimeOffset? booked) => booked is { } at && at >= approvedAt - ClocksDiffer && at <= now + ClocksDiffer ? Seals.Moment(at) : Seals.Moment(now);
    }

    private async Task ReportAsync(Payment payment, ReportReason reason, CancellationToken cancellationToken)
    {
        if (await payments.ReportAsync(payment.Id, reason, cancellationToken))
        {
            log.Reported(payment, reason);
        }
    }

    private static DateTimeOffset Earlier(DateTimeOffset one, DateTimeOffset other) => one < other ? one : other;
}
