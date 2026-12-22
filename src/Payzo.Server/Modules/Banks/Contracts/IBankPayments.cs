namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>
/// Sends payments to banks and asks about them. Nothing that goes wrong here is an error to the caller: a bank that is silent
/// or confused is an everyday thing, and it means that we don't know.
/// </summary>
internal interface IBankPayments
{
    /// <summary>How patient Payzo is with a bank. Each connection has its own times (docs/adr/0008-how-a-bank-connects.md).</summary>
    PaymentTimes TimesOf(string bank);

    /// <summary>Whether a bank can say that money has arrived in an account there.</summary>
    bool CanSayWhatArrived(string bank);

    /// <summary>
    /// Sends the instruction to the payer's bank, once. The payer has to be the current customer, because it goes with the
    /// permission that they gave for their account.
    /// </summary>
    /// <param name="account">The linked account to pay from.</param>
    /// <returns>True if the bank has it. False says nothing: it may have it, or not.</returns>
    Task<bool> SendAsync(PaymentOrder payment, Guid account, CancellationToken cancellationToken);

    /// <summary>Asks one of the two banks how the payment stands. It needs nothing of the payer.</summary>
    Task<BankReply> AskAsync(PaymentOrder payment, PaymentSide side, CancellationToken cancellationToken);
}

/// <param name="Answer">The bank's signed answer, if there is one that counts.</param>
/// <param name="DoesNotFit">The bank answered about something else than this payment, and somebody has to look at that.</param>
internal readonly record struct BankReply(PaymentAtBank? Answer, bool DoesNotFit = false);
