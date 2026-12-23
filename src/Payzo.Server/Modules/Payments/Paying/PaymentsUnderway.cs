using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Payzo.Server.Modules.Payments.Contracts;

namespace Payzo.Server.Modules.Payments.Paying;

internal sealed class PaymentsUnderway : IPaymentsUnderway
{
    public Task<bool> IsAnyFromAsync(DatabaseFacade transaction, Guid linkedAccount, CancellationToken cancellationToken) => transaction.SqlQuery<bool>(
        $"""
        select exists (select from payments.payments where from_account_id = {linkedAccount} and state in ('sending', 'checking')) as "Value"
        """).SingleAsync(cancellationToken);
}
