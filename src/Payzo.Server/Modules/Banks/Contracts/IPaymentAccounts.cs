namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>The linked accounts, as far as other modules need them.</summary>
internal interface IPaymentAccounts
{
    /// <summary>Whether the current customer has linked an account. Without one they can't pay, get money, or look anybody up.</summary>
    Task<bool> HasAnyAsync(CancellationToken cancellationToken);

    /// <summary>An account of the current customer, to pay from.</summary>
    /// <returns>Null if there is none with this id, also if it belongs to somebody else.</returns>
    Task<PaymentAccount?> FindOwnAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Where this customer gets money. Whoever pays them learns its name and nothing else: neither side of a payment sees the
    /// other's bank.
    /// </summary>
    /// <returns>Null if money arrives in no account that Payzo can use, for example because they have linked none.</returns>
    Task<PaymentAccount?> FindReceivingAsync(Guid customer, CancellationToken cancellationToken);
}

/// <param name="Id">Of the linked account.</param>
/// <param name="Bank">The bank's id in the settings.</param>
/// <param name="Number">The whole number of the account.</param>
/// <param name="Name">
/// The full name of its owner, as this bank has it. That is the name for the other side of a payment: whoever pays into the
/// account sees it, and so does whoever gets money from it. No other name of a customer is good for that, because the accounts
/// of a couple can end up in one Payzo account (BANK-2 in the threat model).
/// </param>
internal sealed record PaymentAccount(Guid Id, string Bank, string Number, string Name)
{
    /// <summary>Never the number or the name, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} at {Bank}";
}
