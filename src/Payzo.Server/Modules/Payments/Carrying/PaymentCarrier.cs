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
internal sealed class PaymentCarrier(PaymentStore payments, IBankPayments banks, Seals seals, TimeProvider time)
{
    /// <summary>Longer than sending once and asking both banks can take.</summary>
    private static readonly TimeSpan LongestTurn = TimeSpan.FromSeconds(45);

    /// <summary>How far the clock of a bank may be away from ours.</summary>
    private static readonly TimeSpan ClocksDiffer = TimeSpan.FromMinutes(5);

    /// <summary>A payment without a good seal stays as it is, until people have looked at it.</summary>
    private static readonly TimeSpan LookAtBadSealAgainAfter = TimeSpan.FromDays(1);

    /// <summary>However many messages a bank sends about one payment, nobody asks about it more often than this.</summary>
    private static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a bank that has said something, and then answers nothing, is asked what it meant. A payment without an ending is asked about after
    /// that too, as if the bank had said nothing.
    /// </summary>
    private static readonly TimeSpan AskWhatItMeantFor = TimeSpan.FromDays(7_000);

    /// <param name="place">Where this turn waits: first at the payer's bank, and then at the recipient's.</param>
    public async Task CarryAsync(Guid id, BankPlaces.Place place, CancellationToken cancellationToken)
    {
        var began = time.GetUtcNow();
        if (await payments.TakeAsync(id, Until, cancellationToken) is not { } row)
        {
            return;
        }

        try
        {
            await CarryAsync(row, began, place, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // This copy is being stopped, for example for a new release. Another one goes on at once.
            await payments.SetNextAsync(id, NextTurn.NotBefore(time.GetUtcNow()), CancellationToken.None);
            throw;
        }
        catch (Exception)
        {
            // It may go wrong in the same way each time. People have to hear of this payment all the same.
            var now = await payments.FindAsync(id, cancellationToken);
            await ReportIfLateAsync(now, now.State, cancellationToken);
            // And nobody asks more often than usual because of it. If that is already over, because even the step to "checking" fails, the time
            // for which this turn took the payment stays.
            if (NextOf(now, now.State, began) is var next && next.At > time.GetUtcNow())
            {
                await payments.SetNextAsync(id, next, cancellationToken);
            }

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

    /// <param name="began">When this turn began.</param>
    private async Task CarryAsync(Payment row, DateTimeOffset began, BankPlaces.Place place, CancellationToken cancellationToken)
    {
        if (await OpenAsync(row, cancellationToken) is not { } payment)
        {
            return;
        }

        if (row.State.IsEnding() && row.SentAt is null)
        {
            await banks.SendAsync(payment.ToOrder(), row.FromAccountId, _ => Task.FromResult(true), cancellationToken);
        }

        if (row.State.IsEnding())
        {
            // Before anything else: below here, a payment can be sent.
            await AskAfterTheEndAsync(payment, began, place, cancellationToken);
            return;
        }

        var times = banks.TimesOf(row.FromBank);
        if (row.State == PaymentState.Sending && Age() >= times.ClearAnswerWithin)
        {
            // Said before anybody waits for a bank again. Then it is read once more, with its new state.
            if (!await payments.StepAsync(payment, new(PaymentState.Checking), NextTurn.NotBefore(time.GetUtcNow() + LongestTurn), cancellationToken)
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
                    await payments.NoteHeardAsync(row.Id, CancellationToken.None); // also if this server is just being stopped
                    break;
                case SendOutcome.HeldBack:
                    return; // it has ended, by another copy
                case var outcome and (SendOutcome.NoPermission or SendOutcome.NotFit) when row.SentAt is null:
                    // Nothing has ever gone out, and nothing will. So nobody has to wait for a bank to know that no money left. If
                    // another copy is sending it at this very moment, the step is void, and this turn goes on.
                    var why = outcome == SendOutcome.NoPermission ? PaymentReason.LinkEnded : PaymentReason.NotSentByPayzo;
                    if (await payments.StepAsync(payment, new(PaymentState.Refused, why, OnlyIfUnsent: true), NextTurn.NotBefore(time.GetUtcNow()), cancellationToken))
                    {
                        return;
                    }

                    break;
                case SendOutcome.NoPermission or SendOutcome.Forbidden when row.ForbiddenAt is null:
                    await payments.NoteForbiddenAsync(row.Id, cancellationToken);
                    break;
                case SendOutcome.DoesNotFit:
                    await payments.ReportAsync(row, ReportReason.AnswerDoesNotFit, cancellationToken);
                    break;
            }
        }

        var (verdict, code, lines, isAnswered) = await AskAsync(payment, hasHeard, times, place, cancellationToken);
        var state = payment.Row.State;
        // "Not done yet" is no news in the first seconds.
        var next = verdict is not { } found || (found.State == PaymentState.Checking && state == PaymentState.Sending) ? state : found.State;
        var nextTurn = NextOf(row, next, began, isAnswered || IsTooLongAgo(row));
        if (next == state)
        {
            await payments.SetNextAsync(row.Id, nextTurn, cancellationToken);
        }
        else if (!await payments.StepAsync(payment, StepTo(next, verdict!.Value.Reason, code, lines, row.ApprovedAt), nextTurn, cancellationToken))
        {
            return;
        }

        if (verdict?.Report is { } report)
        {
            await payments.ReportAsync(row, report, cancellationToken);
        }

        await ReportIfLateAsync(row, next, cancellationToken);

        TimeSpan Age() => time.GetUtcNow() - row.ApprovedAt;
    }

    /// <summary>
    /// A bank has said something about a payment that has ended. So both are asked how it stands, and nothing is ever sent. What they say changes
    /// neither the ending nor the books. As long as one of them doesn't answer, they are asked again and again, as about any other payment.
    /// </summary>
    private async Task AskAfterTheEndAsync(OpenPayment payment, DateTimeOffset began, BankPlaces.Place place, CancellationToken cancellationToken)
    {
        var (row, order) = (payment.Row, payment.ToOrder());
        var here = await AskOneAsync(order, PaymentSide.Payer, row, cancellationToken);
        var canSay = banks.CanSayWhatArrived(row.ToBank);
        var there = canSay && place.TryMoveTo(row.ToBank) ? await AskOneAsync(order, PaymentSide.Recipient, row, cancellationToken) : null;

        await payments.NoteLinesAsync(row, AfterTheEnd.Of(row.State, row.Amount, here?.Lines, there?.Lines), cancellationToken);
        if (row.State == PaymentState.Completed && here is { Says: BankSays.Refused, Lines: [] })
        {
            await payments.ReportAsync(row, ReportReason.Contradiction, cancellationToken);
        }

        var (isAnswered, isTooLongAgo) = (here is not null && (there is not null || !canSay), IsTooLongAgo(row));
        if (!isAnswered && isTooLongAgo)
        {
            await payments.ReportAsync(row, ReportReason.NoAnswerAfterTheEnd, cancellationToken);
        }

        await payments.SetNextAsync(row.Id, NextOf(row, row.State, began, isAnswered || isTooLongAgo), cancellationToken);
    }

    /// <returns>The bank's answer, if there is one that counts.</returns>
    private async Task<PaymentAtBank?> AskOneAsync(PaymentOrder order, PaymentSide side, Payment row, CancellationToken cancellationToken)
    {
        var reply = await banks.AskAsync(order, side, cancellationToken);
        if (reply.DoesNotFit)
        {
            await payments.ReportAsync(row, ReportReason.AnswerDoesNotFit, cancellationToken);
        }

        return reply.Answer;
    }

    private bool IsTooLongAgo(Payment row) => time.GetUtcNow() - row.ToldAt >= AskWhatItMeantFor;

    /// <summary>When somebody has to look at a payment again, and whether what its bank said by itself is done with.</summary>
    /// <param name="state">How the payment stands now.</param>
    /// <param name="began">When this turn began.</param>
    /// <param name="isAnswered">Whether the banks have answered what they were asked.</param>
    private NextTurn NextOf(Payment row, PaymentState state, DateTimeOffset began, bool isAnswered = false)
    {
        var (at, now) = (NextAt(row, state), time.GetUtcNow());
        if (row.ToldAt is { } told && !isAnswered)
        {
            // As patient as with a payment that was approved at the moment in which the bank said it.
            var again = now + banks.TimesOf(row.FromBank).WaitAt(now - told);
            at = state.IsEnding() ? again : Earlier(at, again);
        }

        return new(at, began + QuietFor, row.ToldAt, isAnswered);
    }

    /// <summary>When it is time to look at a payment again, if no bank says anything before.</summary>
    /// <param name="state">How the payment stands now.</param>
    private DateTimeOffset NextAt(Payment row, PaymentState state)
    {
        var (times, now) = (banks.TimesOf(row.FromBank), time.GetUtcNow());
        if (state == PaymentState.Settled && row.LeftAt is { } left && now - left >= times.NormalFor)
        {
            // It may stay so for good. If a bank can still say that it arrived or came back, once a day is enough.
            return now + TimeSpan.FromDays(1);
        }

        var usual = now + times.WaitAt(now - row.ApprovedAt);
        // While it is sending, somebody is watching, and has to read in time that we are checking.
        return state == PaymentState.Sending ? Earlier(usual, row.ApprovedAt + times.ClearAnswerWithin) : usual;
    }

    /// <summary>
    /// Tells people about a payment that has no clear answer for too long, and about money that left and isn't there by the usual
    /// time, although the recipient's bank could say so. From any other bank, the daily reports have to say it (#55).
    /// </summary>
    /// <param name="state">How the payment stands now.</param>
    private async Task ReportIfLateAsync(Payment row, PaymentState state, CancellationToken cancellationToken)
    {
        var (times, now) = (banks.TimesOf(row.FromBank), time.GetUtcNow());
        if (state is PaymentState.Sending or PaymentState.Checking && now - row.ApprovedAt >= times.ReportAfter)
        {
            await payments.ReportAsync(row, ReportReason.NoAnswer, cancellationToken);
        }
        else if (state == PaymentState.Settled && now - row.LeftAt >= times.NormalFor && banks.CanSayWhatArrived(row.ToBank))
        {
            await payments.ReportAsync(row, ReportReason.NotArrived, cancellationToken);
        }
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

        await payments.ReportAsync(row, ReportReason.BadSeal, cancellationToken);
        await payments.SetNextAsync(row.Id, NextTurn.NotBefore(time.GetUtcNow() + LookAtBadSealAgainAfter), cancellationToken);
        return null;
    }

    /// <summary>Asks the payer's bank, and the recipient's too if that can help.</summary>
    /// <param name="hasHeard">Whether the payer's bank has shown before that it knows the payment.</param>
    /// <param name="place">Goes along to the recipient's bank. If too many are waiting there, that bank is asked another time.</param>
    /// <returns>
    /// No verdict if there is no answer that counts. Then we know as much as before. And the lines of both banks, and whether each of them that could
    /// help has answered.
    /// </returns>
    private async Task<(Verdict? Verdict, string? Code, IReadOnlyList<SeenLine> Lines, bool IsAnswered)> AskAsync(
        OpenPayment payment, bool hasHeard, PaymentTimes times, BankPlaces.Place place, CancellationToken cancellationToken)
    {
        var (row, order, askedAt, isAnswered) = (payment.Row, payment.ToOrder(), time.GetUtcNow(), true);
        var reply = await banks.AskAsync(order, PaymentSide.Payer, cancellationToken);
        if (reply.DoesNotFit)
        {
            await payments.ReportAsync(row, ReportReason.AnswerDoesNotFit, cancellationToken);
        }

        if (reply.KnowsIt && !hasHeard)
        {
            // Before anything follows from it, and also if nothing does: an answer that couldn't be kept ends nothing, but the bank has the payment.
            // If Payzo forgot that, "I don't know it" could end a payment whose money has left. A server that is just being stopped writes it too.
            await payments.NoteHeardAsync(row.Id, CancellationToken.None);
        }

        if (reply.Answer is not { } answer)
        {
            return (null, null, [], IsAnswered: false);
        }

        if (!answer.IsKnown)
        {
            // The bank never had it, and by now nothing can still be on its way. But only if it never said anything else, and
            // while it still has to remember. From a bank that was stopped it proves nothing: perhaps that is why it was stopped.
            var age = askedAt - row.ApprovedAt;
            var neverHadIt = !hasHeard && row.LeftAt is null && age >= times.UnknownCountsAfter && age < times.RemembersFor && banks.IsFitForPayments(row.FromBank);
            return (neverHadIt ? new Verdict(PaymentState.Refused, row.ForbiddenAt is null ? PaymentReason.BankNotReached : PaymentReason.LinkEnded) : null, null, [], isAnswered);
        }

        List<SeenLine> lines = [.. answer.Lines.Select(line => new SeenLine(PaymentSide.Payer, line))];
        var verdict = Verdict.Of(row.State, row.LeftAt is not null, row.Amount, answer);
        if (!verdict.State.IsEnding() && answer.Says != BankSays.Refused && answer.Lines is not [] && banks.CanSayWhatArrived(order.To.Bank))
        {
            var there = place.TryMoveTo(order.To.Bank) ? await AskOneAsync(order, PaymentSide.Recipient, row, cancellationToken) : null;
            isAnswered = there is not null;
            // That this bank knows the payment is no news: the payer's bank has shown it before anybody asks here.
            if (there is { IsKnown: true })
            {
                verdict = Verdict.Of(row.State, row.LeftAt is not null, row.Amount, answer, there.Lines);
                lines.AddRange(there.Lines.Select(line => new SeenLine(PaymentSide.Recipient, line)));
            }
        }

        return (verdict, answer.Code, lines, isAnswered);
    }

    /// <summary>A step that a bank's answer has led to, with the times from its books.</summary>
    private NextStep StepTo(PaymentState to, PaymentReason? reason, string? code, IReadOnlyList<SeenLine> seen, DateTimeOffset approvedAt)
    {
        var now = time.GetUtcNow();
        var lines = seen.Where(one => one.Side == PaymentSide.Payer).Select(one => one.Line).ToList();
        return new(
            to, reason, code is null ? null : new(code), IsWordOfBank: true,
            // These two come from "I don't know it". Another copy can have heard more while this one was waiting for that.
            OnlyIfUnheard: reason is PaymentReason.BankNotReached or PaymentReason.LinkEnded,
            LeftAt: to is PaymentState.Settled or PaymentState.Completed or PaymentState.Returned ? Likely(lines.Where(line => line.Amount < 0).Min(line => line.BookedAt)) : null,
            BackAt: to == PaymentState.Returned ? Likely(lines.Where(line => line.Amount > 0).Max(line => line.BookedAt)) : null,
            Lines: seen);

        // A bank that says no time, or one that can't be, doesn't get to tell people when something happened. We heard of it now.
        DateTimeOffset Likely(DateTimeOffset? booked) => booked is { } at && at >= approvedAt - ClocksDiffer && at <= now + ClocksDiffer ? Seals.Moment(at) : Seals.Moment(now);
    }

    private static DateTimeOffset Earlier(DateTimeOffset one, DateTimeOffset other) => one < other ? one : other;
}
