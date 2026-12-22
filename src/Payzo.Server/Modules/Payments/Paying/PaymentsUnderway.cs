using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Payments.Contracts;

namespace Payzo.Server.Modules.Payments.Paying;

internal sealed class PaymentsUnderway(PaymentsDbContext database) : IPaymentsUnderway
{
    public async Task<IResult?> WhyNotRemoveAsync(Guid linkedAccount, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Payments.AnyAsync(
            payment => payment.FromAccountId == linkedAccount && (payment.State == PaymentState.Sending || payment.State == PaymentState.Checking), cancellationToken)
            ? PaymentProblems.PaymentUnderway
            : null;
    }
}
