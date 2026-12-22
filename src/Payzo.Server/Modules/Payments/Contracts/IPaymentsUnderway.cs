namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>For whoever wants to remove a linked account.</summary>
internal interface IPaymentsUnderway
{
    /// <summary>
    /// Says whether a payment from this account of the current customer is on its way or being checked. Payzo needs the
    /// account's permission to send it, so removing it has to wait. Payments to the account need nothing from it, and neither
    /// does one whose money has left.
    /// </summary>
    /// <remarks>
    /// A payment can be approved right after this has said no. That does no harm: without the account it is never sent, and
    /// ends as refused. If it was sent before, Payzo goes on asking the bank with a permission of its own.
    /// </remarks>
    /// <param name="linkedAccount">The id of the linked account.</param>
    /// <returns>What to answer, or null if no payment is in the way.</returns>
    Task<IResult?> WhyNotRemoveAsync(Guid linkedAccount, CancellationToken cancellationToken);
}
