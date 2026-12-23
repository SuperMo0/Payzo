using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>For whoever wants to remove a linked account.</summary>
internal interface IPaymentsUnderway
{
    /// <summary>
    /// Whether a payment from this account of the current customer is sending or being checked. Payzo needs the account's permission
    /// to send it, so removing it has to wait. Payments to the account need nothing from it, and neither does one whose money has
    /// left: Payzo asks the bank about it with a permission of its own.
    /// </summary>
    /// <param name="transaction">
    /// The one in which the account is removed. It has the turn for the customer's accounts, so no payment is saved meanwhile. This
    /// only reads and never waits for anybody.
    /// </param>
    /// <param name="linkedAccount">The id of the linked account.</param>
    Task<bool> IsAnyFromAsync(DatabaseFacade transaction, Guid linkedAccount, CancellationToken cancellationToken);
}
