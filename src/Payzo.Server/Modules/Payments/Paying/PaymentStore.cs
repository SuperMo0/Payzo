using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Ledger.Contracts;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Modules.Payments.Repeats;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Paying;

/// <param name="BankCode">What the bank wrote, for the record.</param>
/// <param name="IsWordOfBank">Whether a bank's signed answer led to it, and not only the time.</param>
internal sealed record NextStep(PaymentState To, PaymentReason? Reason = null, AuditCode? BankCode = null, bool IsWordOfBank = false);

/// <summary>
/// Saves payments, step by step. Each step is one transaction: the payment, its step, the ledger, the audit log, the event and
/// what both people see are saved together or not at all. No bank is called in here.
/// </summary>
internal sealed class PaymentStore(
    PaymentsDbContext database, CurrentCustomer customer, Seals seals, Records records, ILedger ledger, IAuditLog audit, TimeProvider time)
{
    /// <summary>
    /// Turns an approved intent into a payment, once. Whoever approves the same intent again gets the payment that it has
    /// become.
    /// </summary>
    /// <param name="approval">The proof that the current customer approved exactly this intent.</param>
    /// <param name="intent">What they saw.</param>
    /// <param name="payerName">For the recipient, who sees who paid them.</param>
    /// <param name="turn">Keeps the answer for when the request comes again.</param>
    public async Task<IResult> SaveAsync(Approval approval, OpenIntent intent, string payerName, Turns.Turn turn, CancellationToken cancellationToken)
    {
        var row = intent.Row;
        approval.MustBeFor(ApprovalSubject.Payment(row.Id));
        var (id, now) = (Guid.CreateVersion7(), Seals.Moment(time.GetUtcNow()));
        var payment = new Payment
        {
            Id = id,
            CustomerId = customer.Id,
            RecipientId = row.RecipientId,
            IntentId = row.Id,
            Uetr = Guid.NewGuid(),
            FromAccountId = row.FromAccountId,
            FromBank = row.FromBank,
            FromAccount = Encrypt(intent.From.Number, "from_account"),
            ToBank = row.ToBank,
            ToAccount = Encrypt(intent.To.Number, "to_account"),
            PayerName = Encrypt(payerName, "payer_name"),
            Note = intent.Note is { } note ? Encrypt(note, "note") : null,
            Amount = row.Amount,
            Currency = row.Currency,
            Fee = row.Fee,
            ApprovedWith = approval.With ?? throw new InvalidOperationException("The proof for a payment comes with the request that pays."),
            ApprovedAt = now,
            State = PaymentState.Sending,
            NextAt = now,
        };
        payment.Seal = seals.SealPayment(payment, intent.From.Number, intent.To.Number);
        var open = new OpenPayment(payment, intent.From, intent.To, payerName, intent.Note);

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Two approvals of the same intent at the same moment wait here for each other.
        await database.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({$"payment-intent/{row.Id}"}, 0))", cancellationToken);
        PaymentRecord record;
        if (await database.Payments.Where(one => one.IntentId == row.Id).Select(one => (Guid?)one.Id).SingleOrDefaultAsync(cancellationToken) is { } existing)
        {
            record = await database.Records.AsNoTracking().SingleAsync(one => one.PaymentId == existing, cancellationToken);
        }
        else
        {
            if (now >= row.ExpiresAt)
            {
                return PaymentProblems.IntentOver;
            }

            record = records.ForPayer(open, intent.RecipientName);
            database.AddRange(payment, StepOf(payment, PaymentState.Sending, reason: null, bankCode: null, now), record, EventOf(payment, PaymentState.Sending, now));
            await database.SaveChangesAsync(cancellationToken);
            await ledger.AddAsync(database.Database, ToLedger(payment), new LedgerStep.Sending(), AuditActor.Customer(customer.Id), cancellationToken);
            await audit.AddAsync(
                database.Database,
                new(AuditActor.Customer(customer.Id), id, LedgerEntryId: null, new AuditDetails.PaymentApproved(row.Id, payment.ApprovedWith, row.Amount, row.Fee, row.RecipientId)),
                cancellationToken);
        }

        if (await turn.KeepAsync(StatusCodes.Status201Created, records.ToResponse(record), cancellationToken) is not { } answer)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return await turn.AgainAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return answer;

        EncryptedText Encrypt(string text, string column) => seals.Encrypt(text, "payments", column, id, customer.Id);
    }

    /// <summary>Takes the next step, because the banks said so or because time has passed.</summary>
    /// <param name="payment">As it was when the decision was made.</param>
    /// <param name="nextAt">When somebody has to take care of it again. An ending needs nobody any more.</param>
    /// <returns>False if the payment isn't in that state any more. Then somebody else has taken a step, and this one is void.</returns>
    public async Task<bool> StepAsync(OpenPayment payment, NextStep step, DateTimeOffset nextAt, CancellationToken cancellationToken)
    {
        var (to, reason, bankCode, isWordOfBank) = step;
        var (row, from, now) = (payment.Row, payment.Row.State, Seals.Moment(time.GetUtcNow()));
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var changed = await database.Payments.Where(one => one.Id == row.Id && one.State == from)
            .ExecuteUpdateAsync(
                one => one.SetProperty(it => it.State, to).SetProperty(it => it.NextAt, nextAt).SetProperty(it => it.LeftAt, it => it.LeftAt ?? (to == PaymentState.Settled ? now : null)),
                cancellationToken);
        if (changed == 0)
        {
            return false;
        }

        database.AddRange(StepOf(row, to, reason, bankCode, now), EventOf(row, to, now));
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

        await UpdateRecordAsync(row.Id, to, reason, now, cancellationToken);
        await database.Database.AsCustomerAsync(
            row.RecipientId, customer,
            async () =>
            {
                // The recipient hears of it once the money has left. Before that, there is nothing that concerns them.
                if (await UpdateRecordAsync(row.Id, to, reason, now, cancellationToken) == 0 && to is PaymentState.Settled or PaymentState.Completed)
                {
                    database.Add(records.ForRecipient(payment, to));
                    await database.SaveChangesAsync(cancellationToken);
                }
            },
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Takes a payment that it is time for, so that no other copy of the server takes care of it meanwhile. If this copy stops,
    /// another one takes over after that time.
    /// </summary>
    /// <param name="until">Says for how long it is taken.</param>
    /// <returns>Null if it isn't time for it any more, because somebody else was faster.</returns>
    public async Task<Payment?> TakeAsync(Guid id, Func<Payment, DateTimeOffset> until, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.Payments.AsNoTracking().SingleOrDefaultAsync(one => one.Id == id && one.NextAt <= now, cancellationToken) is not { } payment || payment.State.IsEnding())
        {
            return null;
        }

        var (seen, next) = (payment.NextAt, until(payment));
        var taken = await database.Payments.Where(one => one.Id == id && one.NextAt == seen && one.State == payment.State)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.NextAt, next), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return taken == 1 ? payment : null;
    }

    /// <summary>A payment of the current customer, as it is now.</summary>
    public async Task<Payment> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Payments.AsNoTracking().SingleAsync(one => one.Id == id, cancellationToken);
    }

    public async Task SetNextAsync(Guid id, DateTimeOffset nextAt, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Payments.Where(one => one.Id == id).ExecuteUpdateAsync(one => one.SetProperty(it => it.NextAt, nextAt), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Written down before the first instruction goes out, because from then on the money may have moved.</summary>
    public async Task NoteSendingAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = Seals.Moment(time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.Payments.Where(one => one.Id == id && one.SentAt == null).ExecuteUpdateAsync(one => one.SetProperty(it => it.SentAt, now), cancellationToken) == 1)
        {
            await audit.AddAsync(database.Database, new(AuditActor.Payzo, id, LedgerEntryId: null, new AuditDetails.PaymentSent(TokenOf.Payer)), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Written down before anybody draws a conclusion: from now on, "I don't know it" from this bank means nothing any more.
    /// </summary>
    public async Task NoteHeardAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = Seals.Moment(time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Payments.Where(one => one.Id == id && one.HeardAt == null).ExecuteUpdateAsync(one => one.SetProperty(it => it.HeardAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Notes something that people have to look at.</summary>
    /// <returns>False if it was noted before.</returns>
    public async Task<bool> ReportAsync(Guid id, ReportReason reason, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isNew = await database.Database.ExecuteSqlAsync(
            $"""
            insert into payments.reports (payment_id, reason, customer_id, at) values ({id}, {reason.ToString()}, {customer.Id}, {time.GetUtcNow()})
            on conflict do nothing
            """,
            cancellationToken) == 1;
        await transaction.CommitAsync(cancellationToken);
        return isNew;
    }

    /// <summary>Of whomever the transaction is for.</summary>
    private Task<int> UpdateRecordAsync(Guid payment, PaymentState state, PaymentReason? reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.Records.Where(record => record.PaymentId == payment).ExecuteUpdateAsync(
            record => record.SetProperty(it => it.State, state).SetProperty(it => it.Reason, reason).SetProperty(it => it.ChangedAt, now), cancellationToken);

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

    private static PaymentEvent EventOf(Payment payment, PaymentState state, DateTimeOffset now) =>
        new() { Id = Guid.CreateVersion7(), Kind = $"payment.{state.ToText()}", PaymentId = payment.Id, At = now };
}
