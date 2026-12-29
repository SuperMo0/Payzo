using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Ledger.Contracts;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Modules.Payments.Limits;
using Payzo.Server.Modules.Payments.Repeats;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Paying;

/// <param name="BankCode">What the bank wrote, for the record.</param>
/// <param name="IsWordOfBank">Whether a bank's signed answer led to it, and not only the time.</param>
/// <param name="OnlyIfUnsent">Whether it counts only if no instruction has ever gone out.</param>
/// <param name="OnlyIfUnheard">Whether it counts only if no bank has ever shown that it knows the payment: in an answer, or by itself.</param>
/// <param name="LeftAt">When the money left, by the bank's books.</param>
/// <param name="BackAt">When it came back.</param>
/// <param name="Lines">What the banks have booked, if this is an ending.</param>
internal sealed record NextStep(
    PaymentState To, PaymentReason? Reason = null, AuditCode? BankCode = null, bool IsWordOfBank = false, bool OnlyIfUnsent = false,
    bool OnlyIfUnheard = false, DateTimeOffset? LeftAt = null, DateTimeOffset? BackAt = null, IReadOnlyList<SeenLine>? Lines = null);

/// <summary>A line that a bank has shown in its answer to our own question.</summary>
/// <param name="Side">Which bank, and so in whose account it is.</param>
/// <param name="Report">Why people have to look at it, if they have to.</param>
/// <param name="GoesBack">Whether it is money of a completed payment that goes back. If it fits, it is booked.</param>
internal readonly record struct SeenLine(PaymentSide Side, LineAtBank Line, ReportReason? Report = null, bool GoesBack = false);

/// <summary>When somebody has to take care of a payment again, and what becomes of a message that a bank has sent by itself.</summary>
/// <param name="At">When it is time, if no bank says anything before.</param>
/// <param name="QuietUntil">Before this, no message makes anybody ask.</param>
/// <param name="ToldAt">What stood in <see cref="Payment.ToldAt"/> when this turn began.</param>
/// <param name="IsAnswered">
/// Whether the banks have answered what they were asked since. Then that message is done with. One that came during the turn never is, because
/// what the banks have answered may be from before it.
/// </param>
internal readonly record struct NextTurn(DateTimeOffset At, DateTimeOffset QuietUntil, DateTimeOffset? ToldAt = null, bool IsAnswered = false)
{
    /// <summary>Nobody else takes care of it until then, whatever a bank says.</summary>
    public static NextTurn NotBefore(DateTimeOffset at) => new(at, at);
}

/// <summary>
/// Saves payments, step by step. Each step is one transaction: the payment, its step, the ledger, the audit log, the event and
/// what both people see are saved together or not at all. No bank is called in here.
/// </summary>
internal sealed class PaymentStore(
    PaymentsDbContext database, CurrentCustomer customer, Seals seals, Records records, IPaymentAccounts accounts, IBankPayments banks, ILedger ledger, IAuditLog audit, Outbox outbox,
    PaymentLog log, SendingLimits limits, IOptions<PaymentsSettings> settings, TimeProvider time)
{
    /// <summary>
    /// Nobody waits for a payment that has ended. And each bank may tell us of every payment, in two or three messages. So those have this time to
    /// come together, and then Payzo asks about all of them at once.
    /// </summary>
    public static readonly TimeSpan GathersFor = TimeSpan.FromMinutes(1);

    /// <summary>
    /// What a phone signed is emptied this long after the last order could go out. Two copies of the server never have exactly the same time, and one that still
    /// wants to send would otherwise believe that somebody has taken it away.
    /// </summary>
    private static readonly TimeSpan ClocksDiffer = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Turns an approved intent into a payment, once. Whoever approves the same intent again gets the payment that it has
    /// become.
    /// </summary>
    /// <param name="approval">The proof that the current customer approved exactly this intent.</param>
    /// <param name="intent">What they saw.</param>
    /// <param name="from">The account to pay from. The recipient sees its name. Null if the person doesn't have it any more.</param>
    /// <param name="turn">Keeps the answer for when the request comes again.</param>
    public async Task<IResult> SaveAsync(Approval approval, OpenIntent intent, PaymentAccount? from, Turns.Turn turn, CancellationToken cancellationToken)
    {
        var row = intent.Row;
        approval.MustBeFor(intent.Subject);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Approvals of one person at the same moment wait here for each other, so none of them pays the same twice, is one too many, or
        // goes over a limit together with the others.
        await database.TakeTurnAsync(customer.Id, cancellationToken);
        var now = Seals.Moment(time.GetUtcNow());
        PaymentResponse record;
        Payment? payment = null;
        if (await database.Payments.Where(one => one.IntentId == row.Id).Select(one => (Guid?)one.Id).SingleOrDefaultAsync(cancellationToken) is { } existing)
        {
            if (await records.FindAsync(existing, cancellationToken) is not { } before)
            {
                return PaymentProblems.UnknownPayment;
            }

            record = before;
        }
        else
        {
            // To an account number that somebody has typed. The next release prepares and saves such payments, and this one can't yet (#38). While both run,
            // the app prepares it once more, and sooner or later the other one answers.
            if (row is not { ToAccountLookup: null, RecipientId: { } recipient })
            {
                return PaymentProblems.IntentOver;
            }

            if (await WhyNotAsync(recipient) is { } refusal)
            {
                return refusal;
            }

            var open = Make();
            payment = open.Row;
            var forPayer = records.ForPayer(open, intent.RecipientName);
            record = records.ToResponse(forPayer);
            database.AddRange(payment, StepOf(payment, PaymentState.Sending, reason: null, bankCode: null, now), forPayer.Row);
            await database.SaveChangesAsync(cancellationToken);
            await ledger.AddAsync(database.Database, ToLedger(payment), new LedgerStep.Sending(), AuditActor.Customer(customer.Id), cancellationToken);
            await audit.AddAsync(
                database.Database,
                new(
                    AuditActor.Customer(customer.Id), payment.Id, LedgerEntryId: null,
                    new AuditDetails.PaymentApproved(row.Id, payment.ApprovedWith, approval.Passkey?.Id, row.Amount, row.Fee, recipient)),
                cancellationToken);
            await outbox.AddAsync(database.Database, new PaymentStepped(payment.Id, PaymentState.Sending.ToText()), cancellationToken);
        }

        if (await turn.KeepAsync(StatusCodes.Status201Created, record, cancellationToken) is not { } answer)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return await turn.AgainAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        if (payment is not null)
        {
            log.Stepped(payment, PaymentState.Sending, reason: null);
        }

        return answer;

        async Task<IResult?> WhyNotAsync(Guid recipient)
        {
            if (now >= row.ExpiresAt)
            {
                return PaymentProblems.IntentOver;
            }

            // It was, when this was prepared. Somebody can have stopped it since.
            if (!banks.IsFitForPayments(row.FromBank))
            {
                return PaymentProblems.BankWithoutPayments;
            }

            // What was paid before this intent was made, the person has read (IntentResponse.SamePayment). But another one can have been
            // approved after that: in a second window, or because its approval got lost on the way and arrived late. Nobody has asked them
            // about that one. It is one question to the database, because a bank can answer at any moment, and between two questions the
            // first one could go from one group to the other.
            var same = await database.ToSameAs(row)
                .Where(one => one.Amount == row.Amount
                    && (one.State == PaymentState.Sending || one.State == PaymentState.Checking
                        || ((one.State == PaymentState.Settled || one.State == PaymentState.Completed) && one.ApprovedAt >= row.MadeAt)))
                .Select(one => one.State)
                .ToListAsync(cancellationToken);
            if (same is not [])
            {
                return same.Any(state => state is PaymentState.Sending or PaymentState.Checking) ? PaymentProblems.SamePaymentUnderway : PaymentProblems.SamePaymentSince;
            }

            if (await database.UnderwayOf(customer.Id).CountAsync(cancellationToken) >= settings.Value.MostUnderway)
            {
                return PaymentProblems.TooManyUnderway;
            }

            var limit = await limits.FindAsync(now, row.NameIsChecked, cancellationToken);
            if (row.Amount > limit.Left)
            {
                log.OverLimit(limit.Kind, at: "payment");
                return PaymentProblems.OverLimit(limit);
            }

            // Always after the lock above, never before it (LinkedAccountsTurn). From here on the account stays until this is saved.
            // After that, the payment itself keeps it from being removed.
            if (from is null || !await database.Database.HoldLinkedAccountAsync(row.FromAccountId, cancellationToken))
            {
                return PaymentProblems.UnknownAccount;
            }

            // Last of all, because nobody can hold somebody else's account.
            PaymentAccount? there = null;
            await database.Database.AsCustomerAsync(
                recipient, customer, async () => there = await accounts.FindReceivingAsync(database.Database, recipient, cancellationToken), cancellationToken);
            return there is null ? PaymentProblems.NotOnPayzo // they have no account any more, or its bank was stopped, and neither is a change that the payer could look at
                : (there.Bank, there.Number, there.Name, there.NameIsChecked) == (intent.To.Bank, intent.To.Number, intent.RecipientName, row.NameIsChecked) ? null
                : PaymentProblems.RecipientChanged;
        }

        OpenPayment Make()
        {
            var id = Guid.CreateVersion7();
            var made = new Payment
            {
                Id = id,
                CustomerId = customer.Id,
                RecipientId = row.RecipientId,
                ToAccountLookup = row.ToAccountLookup,
                IntentId = row.Id,
                Uetr = intent.Uetr,
                FromAccountId = row.FromAccountId,
                FromBank = row.FromBank,
                FromAccount = Encrypt(intent.From.Number, "from_account"),
                ToBank = row.ToBank,
                ToAccount = Encrypt(intent.To.Number, "to_account"),
                NameIsChecked = row.NameIsChecked,
                PayerName = Encrypt(from!.Name, "payer_name"),
                Note = intent.Note is { } note ? Encrypt(note, "note") : null,
                Amount = row.Amount,
                Currency = row.Currency,
                Fee = row.Fee,
                ApprovedWith = approval.With ?? throw new InvalidOperationException("The proof for a payment comes with the request that pays."),
                ApprovedAt = now,
                SignedApproval = approval.Passkey is { } passkey ? seals.Encrypt(passkey.Signed, id, customer.Id) : null,
                State = PaymentState.Sending,
                NextAt = now,
            };
            return seals.Seal(approval, intent, made, from.Name);

            EncryptedText Encrypt(string text, string column) => seals.Encrypt(text, "payments", column, id, customer.Id);
        }
    }

    /// <summary>Takes the next step, because the banks said so or because time has passed.</summary>
    /// <param name="payment">As it was when the decision was made.</param>
    /// <param name="next">When somebody has to take care of it again. An ending needs nobody any more, unless a bank has said something since.</param>
    /// <returns>
    /// False if the payment isn't in that state any more, or if it was sent, or its bank was heard, although the step says that it
    /// wasn't. Then somebody else has done something, and this step is void.
    /// </returns>
    public async Task<bool> StepAsync(OpenPayment payment, NextStep step, NextTurn next, CancellationToken cancellationToken)
    {
        var (to, reason, bankCode, isWordOfBank, onlyIfUnsent, onlyIfUnheard, leftAt, backAt, lines) = step;
        var (row, from, now, isEnding) = (payment.Row, payment.Row.State, Seals.Moment(time.GetUtcNow()), to.IsEnding());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var changed = await database.Payments
            .Where(one => one.Id == row.Id && one.State == from && (!onlyIfUnsent || one.SentAt == null) && (!onlyIfUnheard || (one.HeardAt == null && one.FirstToldAt == null)))
            .ExecuteUpdateAsync(
                one => Set(one, next).SetProperty(it => it.State, to).SetProperty(it => it.LeftAt, it => it.LeftAt ?? (to == PaymentState.Settled ? now : null))
                    .SetProperty(it => it.SignedApproval, it => isEnding ? null : it.SignedApproval), // nobody sends it any more
                cancellationToken);
        if (changed == 0)
        {
            return false;
        }

        database.Add(StepOf(row, to, reason, bankCode, now));
        await database.SaveChangesAsync(cancellationToken);
        LedgerStep? entry = to switch
        {
            PaymentState.Settled => new LedgerStep.Settled(),
            PaymentState.Completed => new LedgerStep.Completed(),
            PaymentState.Refused => new LedgerStep.Refused(),
            PaymentState.Returned => new LedgerStep.Returned(),
            _ => null, // checking changes nothing in the books, and "stopped" comes with staff (#48)
        };
        if (entry is not null)
        {
            await ledger.AddAsync(database.Database, ToLedger(row), entry, AuditActor.Payzo, cancellationToken);
        }

        await audit.AddAsync(
            database.Database,
            new(AuditActor.Payzo, row.Id, LedgerEntryId: null, new AuditDetails.PaymentStep(
                new(from.ToText()), new(to.ToText()), reason is { } why ? new(JsonNamingPolicy.KebabCaseLower.ConvertName($"{why}")) : null, bankCode, isWordOfBank ? TokenOf.Payzo : null)),
            cancellationToken);
        await outbox.AddAsync(database.Database, new PaymentStepped(row.Id, to.ToText()), cancellationToken);

        var amountBack = to == PaymentState.Returned ? row.Amount : (long?)null; // a part of it comes with "stopped" (#48)
        await UpdateRecordAsync();
        // Somebody who isn't on Payzo has the money in their bank account, and nothing here.
        if (row.RecipientId is { } recipient)
        {
            await database.Database.AsCustomerAsync(
                recipient, customer,
                async () =>
                {
                    // The recipient hears of it once the money has left. Before that, there is nothing that concerns them.
                    if (await UpdateRecordAsync() == 0 && to is PaymentState.Settled or PaymentState.Completed)
                    {
                        database.Add(records.ForRecipient(payment, recipient, to, leftAt).Row);
                        await database.SaveChangesAsync(cancellationToken);
                    }
                },
                cancellationToken);
        }

        var (reports, halfSince) = await AddLinesAsync(row, to, lines ?? [], cancellationToken);
        if (halfSince is not null)
        {
            // Money is back already, and the other bank hasn't shown its half. Perhaps nobody has asked it. So this payment goes on as if a bank had just spoken.
            await database.Payments.Where(one => one.Id == row.Id)
                .ExecuteUpdateAsync(one => one.SetProperty(it => it.ToldAt, it => it.ToldAt ?? now).SetProperty(it => it.NextAt, now + GathersFor), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        log.Stepped(row, to, reason);
        reports.ForEach(why => log.Reported(row, why));
        return true;

        // Of whomever the transaction is for.
        Task<int> UpdateRecordAsync() => database.Records.Where(record => record.PaymentId == row.Id).ExecuteUpdateAsync(
            record => record.SetProperty(it => it.State, to).SetProperty(it => it.Reason, reason).SetProperty(it => it.ChangedAt, now)
                .SetProperty(it => it.LeftAt, it => it.LeftAt ?? leftAt).SetProperty(it => it.BackAt, it => it.BackAt ?? backAt).SetProperty(it => it.AmountBack, amountBack),
            cancellationToken);
    }

    /// <summary>
    /// Takes a payment that it is time for, so that no other copy of the server takes care of it meanwhile. If this copy stops,
    /// another one takes over after that time. Once no order can go out any more, this also empties what the phone signed. That way it is gone whatever becomes of
    /// the payment, because somebody takes care of each until it ends.
    /// </summary>
    /// <param name="until">Says for how long it is taken.</param>
    /// <returns>Null if it isn't time for it any more, because somebody else was faster.</returns>
    public async Task<Payment?> TakeAsync(Guid id, Func<Payment, DateTimeOffset> until, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.Payments.AsNoTracking().SingleOrDefaultAsync(one => one.Id == id && one.NextAt <= now, cancellationToken) is not { } payment
            || (payment.State.IsEnding() && payment.ToldAt is null))
        {
            return null;
        }

        var (seen, next) = (payment.NextAt, until(payment));
        var isTooLateToSend = now - payment.ApprovedAt >= banks.TimesOf(payment.FromBank).SendFor + ClocksDiffer;
        var taken = await database.Payments.Where(one => one.Id == id && one.NextAt == seen && one.State == payment.State)
            .ExecuteUpdateAsync(
                one => Set(one, NextTurn.NotBefore(next)).SetProperty(it => it.SignedApproval, it => isTooLateToSend ? null : it.SignedApproval), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return taken == 1 ? payment : null;
    }

    /// <summary>
    /// Notes that a bank has said something about a payment by itself, so that somebody asks the banks soon. Nothing else follows from it, but that
    /// nobody believes any more that the payer's bank never got the payment. Two messages at the same moment count one after the other, so whoever is
    /// just asking notices both.
    /// </summary>
    /// <param name="lines">What the message says that was booked. Empty if it says something else.</param>
    /// <returns>False if it says nothing new about a payment that has ended: only what its ending was booked with. When in doubt, it is new.</returns>
    public async Task<bool> WakeAsync(Guid id, IReadOnlyList<ToldLine> lines, CancellationToken cancellationToken)
    {
        var now = Seals.Moment(time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Money on its way back is always new. It goes the other way than the payment. And as long as a payment has no ending, no line of it is known.
        if (lines is not [] && lines.All(line => line.Side == PaymentSide.Payer ? line.Amount < 0 : line.Amount > 0)
            && lines.All((await KnownLinesAsync(id, cancellationToken)).Contains))
        {
            return false;
        }

        // Of a payment that has ended, the time of its next turn means something only if a bank has spoken before.
        await database.Database.ExecuteSqlAsync(
            $"""
            update payments.payments set
              told_at = greatest({now}, told_at + interval '1 microsecond'), first_told_at = coalesce(first_told_at, {now}),
              next_at = case when state in ('sending', 'checking', 'settled') then least(next_at, greatest({now}, quiet_until))
                else least(case when told_at is not null then next_at end, {now + GathersFor}) end
            where id = {id}
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Notes what the banks have booked for a payment that has ended, books what went back since, and tells people what is wrong with it.</summary>
    /// <returns>If one bank has shown money that went back, and the other one hasn't yet: since when. Null if nothing is missing.</returns>
    public async Task<DateTimeOffset?> NoteLinesAsync(OpenPayment payment, IReadOnlyList<SeenLine> lines, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (reports, halfSince) = await AddLinesAsync(payment.Row, payment.Row.State, lines, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        reports.ForEach(reason => log.Reported(payment.Row, reason));
        return halfSince;
    }

    /// <summary>
    /// Notes each line once. One that is there already with another amount contradicts what the bank has said before, and nothing follows from it. What goes back
    /// is booked, also if the line was noted long ago: only the ledger knows what it has.
    /// </summary>
    /// <param name="ending">How the payment stands now.</param>
    /// <returns>What people don't know yet, for the log, and since when one half of what went back is missing.</returns>
    private async Task<(List<ReportReason> Reports, DateTimeOffset? HalfSince)> AddLinesAsync(
        Payment payment, PaymentState ending, IReadOnlyList<SeenLine> lines, CancellationToken cancellationToken)
    {
        // Always in the same order. Two copies of the server can do this at the same moment, and in two orders each would wait for the other.
        foreach (var (side, line, _, _) in lines.OrderBy(seen => seen.Side).ThenBy(seen => seen.Line.Reference, StringComparer.Ordinal))
        {
            await database.Database.ExecuteSqlAsync(
                $"""
                insert into payments.lines (payment_id, side, reference, amount, customer_id, seen_at)
                values ({payment.Id}, {side.ToString()}, {line.Reference}, {line.Amount}, {customer.Id}, {time.GetUtcNow()})
                on conflict do nothing
                """,
                cancellationToken);
        }

        var known = lines is [] ? [] : await KnownLinesAsync(payment.Id, cancellationToken);
        var wrong = lines.Select(seen => AgreesWithBefore(seen) ? seen.Report : ReportReason.Contradiction).ToList();
        DateTimeOffset? halfSince = null;
        if (ending == PaymentState.Completed)
        {
            (var isForPeople, halfSince) = await BookAsync(payment, lines.Where(seen => seen.GoesBack && AgreesWithBefore(seen)), cancellationToken);
            wrong.Add(isForPeople ? ReportReason.CameBackAfterTheEnd : null);
        }

        var reports = new List<ReportReason>();
        foreach (var why in wrong.OfType<ReportReason>().Distinct())
        {
            if (await AddReportAsync(payment, why, cancellationToken))
            {
                reports.Add(why);
            }
        }

        return (reports, halfSince);

        // With all that this bank has shown so far.
        bool AgreesWithBefore(SeenLine seen) => known.Contains(new(seen.Side, seen.Line.Reference, seen.Line.Amount))
            && (!seen.GoesBack || AfterTheEnd.CanGoBack(seen.Side, payment.Amount, known));
    }

    /// <summary>
    /// A bank can cut the money into as many parts as it likes, and each is a message on the phone and an email. After so many of one payment, a person hears of no
    /// more: they are booked, and people look at it.
    /// </summary>
    private const int MostPartsTold = 10;

    /// <summary>
    /// Books money of a completed payment that went back, each half on the word of its own bank. With each half, and in the same transaction, the person in whose
    /// account it moved sees it and hears of it. If the recipient's bank can't speak, both halves are booked at once, and both people see it. A recipient who
    /// isn't on Payzo sees nothing, and their half is booked all the same.
    /// </summary>
    /// <returns>Whether people have to look at it, and since when one half is missing.</returns>
    private async Task<(bool IsForPeople, DateTimeOffset? HalfSince)> BookAsync(Payment payment, IEnumerable<SeenLine> lines, CancellationToken cancellationToken)
    {
        var tellsUs = banks.CanSayWhatArrived(payment.ToBank);
        // A bank can also show one line twice in one answer.
        var moves = lines.DistinctBy(MoveOf).ToDictionary(MoveOf, seen => seen.Line);
        var (added, doNotFit, tooEarly, halfSince) = await ledger.AddMovedAsync(database.Database, ToLedger(payment), [.. moves.Keys], AuditActor.Payzo, cancellationToken);
        var isForPeople = doNotFit is not [];
        foreach (var move in added)
        {
            var line = moves[move];
            if (move is LedgerStep.CameBack)
            {
                await AddPartAsync(payment.CustomerId, line, Verdict.ReasonOf(line.WhyBack));
            }

            if (move is LedgerStep.LeftAgain or LedgerStep.CameBack { RecipientBankTellsUs: false } && payment.RecipientId is { } recipient)
            {
                await database.Database.AsCustomerAsync(recipient, customer, () => AddPartAsync(recipient, line, reason: null), cancellationToken);
            }
        }

        // Nobody hears of these, and people have to look at so many all the same.
        if (payment.RecipientId is null && added.Any(move => move is LedgerStep.LeftAgain)
            && await database.Lines.CountAsync(line => line.PaymentId == payment.Id && line.Side == PaymentSide.Recipient && line.Amount < 0, cancellationToken) > MostPartsTold)
        {
            isForPeople = true;
        }

        if (tooEarly is not [])
        {
            var names = tooEarly.Select(move => move.BankReference).ToList();
            var seenAt = await database.Lines.Where(line => line.PaymentId == payment.Id && line.Side == PaymentSide.Recipient && names.Contains(line.Reference))
                .MinAsync(line => line.SeenAt, cancellationToken);
            halfSince = halfSince < seenAt ? halfSince : seenAt;
        }

        return (isForPeople, halfSince);

        LedgerStep.Moved MoveOf(SeenLine seen) => seen.Side == PaymentSide.Payer
            ? new LedgerStep.CameBack(seen.Line.Reference, seen.Line.Amount, tellsUs)
            : new LedgerStep.LeftAgain(seen.Line.Reference, -seen.Line.Amount);

        // In a transaction for this person.
        async Task AddPartAsync(Guid person, LineAtBank line, PaymentReason? reason)
        {
            var (now, amount) = (Seals.Moment(time.GetUtcNow()), Math.Abs(line.Amount));
            var part = new MoneyBack
            {
                Id = Guid.CreateVersion7(),
                CustomerId = person,
                PaymentId = payment.Id,
                Amount = amount,
                Currency = payment.Currency,
                Reason = reason,
                BackAt = BankClock.Likely(line.BookedAt, payment.ApprovedAt, now),
                BookedAt = now,
            };
            await database.Records.Where(record => record.PaymentId == payment.Id).ExecuteUpdateAsync(
                record => record.SetProperty(it => it.AmountBack, it => (it.AmountBack ?? 0) + amount).SetProperty(it => it.BackAt, it => it.BackAt > part.BackAt ? it.BackAt : part.BackAt)
                    .SetProperty(it => it.Reason, reason).SetProperty(it => it.ChangedAt, now),
                cancellationToken);
            if (await database.MoneyBack.CountAsync(one => one.PaymentId == payment.Id, cancellationToken) >= MostPartsTold)
            {
                isForPeople = true;
                return;
            }

            database.Add(part);
            await database.SaveChangesAsync(cancellationToken);
            await outbox.AddAsync(database.Database, new MoneyCameBack(payment.Id, part.Id), cancellationToken);
        }
    }

    private Task<List<ToldLine>> KnownLinesAsync(Guid payment, CancellationToken cancellationToken) =>
        database.Lines.Where(line => line.PaymentId == payment).Select(line => new ToldLine(line.Side, line.Reference, line.Amount)).ToListAsync(cancellationToken);

    /// <summary>A payment of the current customer, as it is now.</summary>
    public async Task<Payment> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Payments.AsNoTracking().SingleAsync(one => one.Id == id, cancellationToken);
    }

    public async Task SetNextAsync(Guid id, NextTurn next, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Payments.Where(one => one.Id == id).ExecuteUpdateAsync(one => Set(one, next), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Ends a turn, in one statement with everything else that it changes. A message that came since the turn began waits in
    /// <see cref="Payment.ToldAt"/>, which is another one by then. It stays there, and the next turn comes soon.
    /// </summary>
    private UpdateSettersBuilder<Payment> Set(UpdateSettersBuilder<Payment> one, NextTurn next)
    {
        var (at, quietUntil, toldAt, isAnswered) = next;
        var now = time.GetUtcNow();
        var soon = quietUntil > now ? quietUntil : now;
        var sooner = soon < at ? soon : at;
        return one
            .SetProperty(it => it.NextAt, it => it.ToldAt != null && it.ToldAt != toldAt ? sooner : at)
            .SetProperty(it => it.ToldAt, it => isAnswered && it.ToldAt == toldAt ? null : it.ToldAt)
            .SetProperty(it => it.QuietUntil, quietUntil);
    }

    /// <summary>Written down before each instruction goes out, because from then on the money may have moved.</summary>
    /// <returns>False if the payment has ended meanwhile, because another copy found that it can't be sent. Then it must not go out.</returns>
    public async Task<bool> NoteSendingAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = Seals.Moment(time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var underway = database.UnderwayOf(customer.Id).Where(one => one.Id == id);
        var isFirst = await underway.Where(one => one.SentAt == null).ExecuteUpdateAsync(one => one.SetProperty(it => it.SentAt, now), cancellationToken) == 1;
        if (!isFirst && !await underway.AnyAsync(cancellationToken))
        {
            return false;
        }

        if (isFirst)
        {
            await audit.AddAsync(database.Database, new(AuditActor.Payzo, id, LedgerEntryId: null, new AuditDetails.PaymentSent(TokenOf.Payer)), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Written down when somebody at the bank says that Payzo may not use the account any more.</summary>
    public async Task NoteForbiddenAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = Seals.Moment(time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Payments.Where(one => one.Id == id && one.ForbiddenAt == null).ExecuteUpdateAsync(one => one.SetProperty(it => it.ForbiddenAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Written down before anybody draws a conclusion: from now on, "I don't know it" from this bank means nothing any more. And the order never goes out again, so
    /// what the phone signed has done its work.
    /// </summary>
    public async Task NoteHeardAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = Seals.Moment(time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Payments.Where(one => one.Id == id && one.HeardAt == null).ExecuteUpdateAsync(
            one => one.SetProperty(it => it.HeardAt, now).SetProperty(it => it.SignedApproval, (EncryptedText?)null), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Notes something about a payment of the current customer that people have to look at, and tells the operator, once.</summary>
    public async Task ReportAsync(Payment payment, ReportReason reason, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isNew = await AddReportAsync(payment, reason, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (isNew)
        {
            log.Reported(payment, reason);
        }
    }

    private async Task<bool> AddReportAsync(Payment payment, ReportReason reason, CancellationToken cancellationToken) => await database.Database.ExecuteSqlAsync(
        $"""
        insert into payments.reports (payment_id, reason, customer_id, at) values ({payment.Id}, {reason.ToString()}, {customer.Id}, {time.GetUtcNow()})
        on conflict do nothing
        """,
        cancellationToken) == 1;

    private static LedgerPayment ToLedger(Payment payment) => new(payment.Id, payment.FromBank, payment.ToBank, payment.Amount);

    private static PaymentStep StepOf(Payment payment, PaymentState state, PaymentReason? reason, AuditCode? bankCode, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        PaymentId = payment.Id,
        CustomerId = payment.CustomerId,
        State = state,
        Reason = reason,
        BankCode = bankCode?.ToString(),
        At = now,
    };
}
