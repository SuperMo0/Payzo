namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>
/// Sends payments to banks and asks about them. Nothing that goes wrong at a bank is an error to the caller: one that is silent
/// or confused is an everyday thing, and it means that we don't know. Only if Payzo's database refuses to keep what Payzo wants to say
/// (ADR 0010), this throws, and nothing was sent.
/// </summary>
internal interface IBankPayments
{
    /// <summary>The banks that Payzo reaches now. There can be payments from others, which aren't in the settings any more.</summary>
    IEnumerable<string> All { get; }

    /// <summary>How patient Payzo is with a bank. Each connection has its own times (docs/adr/0008-how-a-bank-connects.md).</summary>
    PaymentTimes TimesOf(string bank);

    /// <summary>
    /// Whether payments can start and end at a bank. If not, its connection hasn't shown that a payment is safe there
    /// (docs/adr/0008-how-a-bank-connects.md). About one that is on its way already, Payzo still asks.
    /// </summary>
    bool IsFitForPayments(string bank);

    /// <summary>Whether a bank can say that money has arrived in an account there.</summary>
    bool CanSayWhatArrived(string bank);

    /// <summary>
    /// Sends the instruction to the payer's bank, once. The payer has to be the current customer, because it goes with the
    /// permission that they gave for their account.
    /// </summary>
    /// <param name="account">The linked account to pay from.</param>
    /// <param name="goesOut">
    /// Called right before the instruction leaves Payzo. From then on, the bank may have it. If it answers no, nothing is sent.
    /// </param>
    Task<SendOutcome> SendAsync(PaymentOrder payment, Guid account, Func<CancellationToken, Task<bool>> goesOut, CancellationToken cancellationToken);

    /// <summary>Asks one of the two banks how the payment stands. It needs nothing of the payer.</summary>
    Task<BankReply> AskAsync(PaymentOrder payment, PaymentSide side, CancellationToken cancellationToken);
}

internal enum SendOutcome
{
    /// <summary>The bank may have it, or not.</summary>
    Unclear,

    /// <summary>The bank has it.</summary>
    Taken,

    /// <summary>
    /// It went out, and the answer was that Payzo may not do this. Nobody has signed that, so the bank may have it all the
    /// same. If it turns out that the bank never did, this is why.
    /// </summary>
    Forbidden,

    /// <summary>It didn't go out: the person has removed the account, or their bank gives no permission for it any more.</summary>
    NoPermission,

    /// <summary>
    /// It didn't go out: Payzo doesn't use one of the two banks for payments any more (<see cref="IBankPayments.IsFitForPayments"/>). That
    /// says nothing about an instruction that went out before.
    /// </summary>
    NotFit,

    /// <summary>The bank's signed answer was about something else than this payment, and somebody has to look at that.</summary>
    DoesNotFit,

    /// <summary>It didn't go out, because the caller said so.</summary>
    HeldBack,
}

/// <param name="Answer">The bank's signed answer, if there is one that counts. Only this says how the payment stands.</param>
/// <param name="DoesNotFit">The bank answered about something else than this payment, and somebody has to look at that.</param>
/// <param name="HasItAllTheSame">
/// No answer counts, and still the bank has shown that it has the payment. It said so to our own question, and that couldn't be kept or had the
/// wrong time (docs/adr/0010-kept-messages.md).
/// </param>
internal readonly record struct BankReply(PaymentAtBank? Answer, bool DoesNotFit = false, bool HasItAllTheSame = false)
{
    /// <summary>
    /// Whether the bank has shown that it has the payment, with an answer that counts or not. From then on, "I don't know it" from this bank
    /// means nothing any more. Whoever hears this writes it down before anything else.
    /// </summary>
    public bool KnowsIt => HasItAllTheSame || Answer is { IsKnown: true };
}
