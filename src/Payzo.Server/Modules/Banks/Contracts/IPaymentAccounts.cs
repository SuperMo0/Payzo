namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>The linked accounts, as far as payments need them.</summary>
internal interface IPaymentAccounts
{
    /// <summary>Whether the current customer has linked an account. Without one they can't pay, get money, or look anybody up.</summary>
    Task<bool> HasAnyAsync(CancellationToken cancellationToken);

    /// <summary>An account of the current customer, to pay from.</summary>
    /// <returns>Null if there is none with this id, also if it belongs to somebody else.</returns>
    Task<PaymentAccount?> FindOwnAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Where this customer gets money. Whoever pays them must never learn it: neither side of a payment sees the other's bank.
    /// </summary>
    /// <returns>Null if they have linked no account.</returns>
    Task<PaymentAccount?> FindReceivingAsync(Guid customer, CancellationToken cancellationToken);

    /// <summary>What people call a bank, in the language that the app asks for.</summary>
    /// <param name="bank">Its id. Payments remember it longer than Payzo may reach the bank, and then it is all there is.</param>
    string NameOf(string bank);
}

/// <param name="Id">Of the linked account.</param>
/// <param name="Bank">The bank's id in the settings.</param>
/// <param name="Number">The whole number of the account.</param>
internal sealed record PaymentAccount(Guid Id, string Bank, string Number)
{
    /// <summary>Never the number, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} at {Bank}";
}
