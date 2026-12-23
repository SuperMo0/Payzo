using Microsoft.EntityFrameworkCore.Infrastructure;
using Payzo.Server.Database;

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
    /// <returns>
    /// Null if money arrives in no account that Payzo can use, for example because they have linked none, or because that bank isn't fit for
    /// payments (<see cref="IBankPayments.IsFitForPayments"/>).
    /// </returns>
    Task<PaymentAccount?> FindReceivingAsync(Guid customer, CancellationToken cancellationToken);

    /// <summary>
    /// The same, for whoever saves something about this customer and needs to know where they get money at that moment. It asks
    /// over that transaction, which has to be for this customer meanwhile (<see cref="ForAnotherCustomer.AsCustomerAsync"/>). A
    /// request that holds one connection and waits for a second can stop the whole server.
    /// </summary>
    Task<PaymentAccount?> FindReceivingAsync(DatabaseFacade transaction, Guid customer, CancellationToken cancellationToken);

    /// <summary>What people call a bank, in the language that the app asks for.</summary>
    /// <param name="bank">Its id. Payments remember it longer than Payzo may reach the bank, and then it is all there is.</param>
    string NameOf(string bank);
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
    /// <summary>
    /// False for an account whose bank can't say whose it is (ADR 0008), so that nobody has checked the name. Less can be sent to
    /// such accounts. Whoever finds an account has to say it: there is no default that somebody could forget to change.
    /// </summary>
    public required bool NameIsChecked { get; init; }

    /// <summary>Never the number or the name, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} at {Bank}";
}
