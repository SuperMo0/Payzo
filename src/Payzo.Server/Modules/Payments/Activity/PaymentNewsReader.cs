using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Contracts;

namespace Payzo.Server.Modules.Payments.Activity;

internal sealed class PaymentNewsReader(PaymentsDbContext database, Seals seals, PaymentLog log) : IPaymentNews
{
    /// <summary>
    /// Shows this transaction the one payment with exactly this id (the policy <c>announced</c>). It counts only for the worker's
    /// user of the database, which may read nothing of it but the ids of the two people. A server can't do this.
    /// </summary>
    public const string AnnouncedSetting = "payzo.announced_payment";

    public async Task<PaymentPeople?> FindPeopleAsync(Guid payment, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync($"select set_config({AnnouncedSetting}, {payment.ToString()}, true)", cancellationToken);
        return await database.Payments.Where(one => one.Id == payment).Select(one => new PaymentPeople(one.CustomerId, one.RecipientId)).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<PaymentNews?> FindAsync(Guid payment, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await OpenAsync(payment, cancellationToken) is not { Row: var record } open)
        {
            return null;
        }

        var step = record is { State: PaymentState.Completed, AmountBack: not null } ? PaymentSteps.CompletedAndBack : record.State.ToText();
        return new(
            step, record.IsIncoming, open.Person, record.Amount, record.Number, record.ApprovedAt, record.BackAt,
            IsAccountNotUsable: !record.IsIncoming && record.Reason == PaymentReason.AccountNotUsable);
    }

    public async Task<MoneyBackNews?> FindBackAsync(MoneyCameBack what, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.MoneyBack.AsNoTracking().SingleOrDefaultAsync(one => one.Id == what.PartId && one.PaymentId == what.PaymentId, cancellationToken) is not { } part
            || await OpenAsync(part.PaymentId, cancellationToken) is not { Row: var record } open)
        {
            return null;
        }

        return new(
            record.IsIncoming, open.Person, part.Amount, record.Amount, record.Number, record.ApprovedAt, part.BackAt,
            IsAccountNotUsable: part.Reason == PaymentReason.AccountNotUsable);
    }

    /// <returns>What the current customer sees of a payment. Null if there is nothing, or if somebody has changed it.</returns>
    private async Task<OpenRecord?> OpenAsync(Guid payment, CancellationToken cancellationToken)
    {
        if (await database.Records.AsNoTracking().SingleOrDefaultAsync(one => one.PaymentId == payment, cancellationToken) is not { } record)
        {
            return null;
        }

        if (!seals.TryOpen(record, out var open))
        {
            log.RecordNotShown(record.PaymentId, record.Id);
        }

        return open;
    }
}
