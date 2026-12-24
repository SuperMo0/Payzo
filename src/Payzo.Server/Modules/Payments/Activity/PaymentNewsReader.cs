using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Payments.Contracts;

namespace Payzo.Server.Modules.Payments.Activity;

internal sealed class PaymentNewsReader(PaymentsDbContext database, Records records) : IPaymentNews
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
        var record = await database.Records.AsNoTracking().Where(one => one.PaymentId == payment).ToListAsync(cancellationToken);
        return records.Open(record).Select(open => new PaymentNews(open.Row.State.ToText(), open.Row.IsIncoming, open.Person, open.Row.Amount)).SingleOrDefault();
    }
}
