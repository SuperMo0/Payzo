using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Banks.Connections;

/// <summary>
/// The one way to reach a bank. A connection stands for one bank, or for a network with several, and hides everything
/// that is special about them. docs/adr/0004-bank-connection.md says what each has to keep to.
/// </summary>
internal interface IBankConnection
{
    /// <summary>A short name for the log and for the address to which its banks send people back.</summary>
    string Id { get; }

    IReadOnlyList<Bank> Banks { get; }

    /// <summary>How long payments are sent here, how often to ask, and when to give up waiting.</summary>
    PaymentTimes Times { get; }

    /// <summary>Whether this connection has shown all of <see cref="PaymentRules"/>. If not, no payment starts or ends at its banks.</summary>
    bool IsFitForPayments { get; }

    /// <summary>Asks the bank to link an account. Nothing about the person is in the address that comes back.</summary>
    /// <param name="link">Who wants to link what.</param>
    /// <param name="browser">The person's request. A connection can leave a cookie, to know this browser again.</param>
    /// <returns>The bank's own page, where the person agrees or doesn't.</returns>
    /// <exception cref="BankConnectionException">The bank didn't answer, or refused.</exception>
    Task<Uri> StartLinkAsync(LinkStart link, HttpContext browser, CancellationToken cancellationToken);

    /// <summary>
    /// Finishes the link after the person came back. It counts only for the same customer in the same browser, once, and
    /// only if the answer comes from the bank that was asked.
    /// </summary>
    /// <param name="answer">What came back.</param>
    /// <param name="phoneNumber">The number that the customer has proven. The bank says only whether it knows the person by it.</param>
    /// <param name="browser">The person's request.</param>
    /// <param name="onPermission">
    /// Gets what <see cref="GiveBackAsync"/> needs, as soon as the bank has given a permission and before anything else is asked.
    /// Whoever calls this method then sees to it that the permission goes back if it isn't used, also after an exception.
    /// </param>
    /// <exception cref="BankConnectionException">The person didn't agree, the answer doesn't count, or the bank didn't answer.</exception>
    Task<LinkedAtBank> FinishLinkAsync(
        LinkReturn answer, string phoneNumber, HttpContext browser, Func<Bank, string, Task> onPermission, CancellationToken cancellationToken);

    /// <summary>
    /// Asks what can be spent now from an account. Only a bank with <see cref="BankAbility.LiveBalance"/> can say it.
    /// Nobody may store, cache or log the answer.
    /// </summary>
    /// <param name="access">What <see cref="FinishLinkAsync"/> gave for this account.</param>
    /// <param name="account">The answer counts only if it is about this one.</param>
    /// <returns>Hundredths of a lira. Below zero if the account is overdrawn.</returns>
    /// <exception cref="BankConnectionException">The bank didn't answer, the link has ended, or the answer makes no sense.</exception>
    Task<long> ReadBalanceAsync(string access, AccountAtBank account, CancellationToken cancellationToken);

    /// <summary>
    /// Tells the payer's bank to pay. Sending the same payment again moves no more money, because the bank knows its
    /// references. Nothing that comes back says how the payment ended: only <see cref="AskPaymentAsync"/> does.
    /// </summary>
    /// <param name="payment">Always the same for one payment.</param>
    /// <param name="access">What <see cref="FinishLinkAsync"/> gave for the payer's account.</param>
    /// <param name="goesOut">
    /// Called right before the instruction leaves Payzo, when everything else is ready. From then on, the bank may have it. If it
    /// answers no, nothing is sent.
    /// </param>
    /// <returns>True if the bank has the instruction. False if it wasn't sent, because <paramref name="goesOut"/> said no.</returns>
    /// <exception cref="BankConnectionException">
    /// Payzo can't tell whether the bank has it. With <see cref="BankProblem.LinkEnded"/>, the bank gave no permission for it any
    /// more, so this message was never sent. An earlier one may have been. It is never <see cref="BankProblem.Refused"/>.
    /// Any other exception means that the database refused to keep the instruction (docs/adr/0010-kept-messages.md), and it wasn't sent either.
    /// </exception>
    Task<bool> SendPaymentAsync(PaymentOrder payment, string access, Func<CancellationToken, Task<bool>> goesOut, CancellationToken cancellationToken);

    /// <summary>
    /// Asks one of the two banks how a payment stands. It needs nothing of the person, so it still works after the link has
    /// ended.
    /// </summary>
    /// <returns>
    /// The bank's signed answer to exactly this question, if everything in it fits the payment, and if it is kept as proof. Otherwise only
    /// whether it has shown that it has the payment.
    /// </returns>
    /// <exception cref="BankConnectionException">
    /// There is no answer that counts. Nothing follows from that. With <see cref="BankProblem.DoesNotFit"/>, somebody has to
    /// look at it. It is never <see cref="BankProblem.Refused"/> or <see cref="BankProblem.LinkEnded"/>. Any other exception means that the
    /// database refused to keep the question (docs/adr/0010-kept-messages.md), and it wasn't asked.
    /// </exception>
    Task<BankReply> AskPaymentAsync(PaymentOrder payment, PaymentSide side, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a message that somebody has brought to the door of this connection and that is said to be from its bank. If it really is, and is about a
    /// payment of this bank, Payzo soon asks how that stands. Nothing else follows from it. The bank never hears whether there is such a
    /// payment.
    /// </summary>
    /// <param name="message">Anybody can have written it.</param>
    /// <returns>
    /// What became of the message. If this throws, for example because the database doesn't answer, nobody has kept it, and it has to come again.
    /// </returns>
    Task<TakenMessage> TakeMessageAsync(string message, CancellationToken cancellationToken);

    /// <summary>Tells the bank that Payzo doesn't use its permission, so that the bank forgets it.</summary>
    Task GiveBackAsync(string access, CancellationToken cancellationToken);
}

/// <summary>
/// Who wants to link what. It takes the person's approval, so no connection can begin a link without one. When they come
/// back, only a link that began here goes on.
/// </summary>
internal sealed class LinkStart
{
    public LinkStart(Approval approval, Guid customerId, Bank bank, string phoneNumber, Uri returnTo)
    {
        approval.MustBeFor(ApprovalSubject.LinkAccount);
        (CustomerId, Bank, PhoneNumber, ReturnTo) = (customerId, bank, phoneNumber, returnTo);
    }

    public Guid CustomerId { get; }

    public Bank Bank { get; }

    /// <summary>The one that the customer has proven, such as +963944123456.</summary>
    public string PhoneNumber { get; }

    /// <summary>The page of the app to which the bank sends the person back.</summary>
    public Uri ReturnTo { get; }
}

/// <summary>What the bank put into the address with which the person came back.</summary>
/// <param name="ReturnedTo">That address, without the rest.</param>
internal sealed record LinkReturn(string? Code, string? State, string? Issuer, string? Error, Uri ReturnedTo);

/// <summary>What the bank says once the person has agreed.</summary>
/// <param name="PersonReference">The bank's lasting reference for this person. It is the same for each of their accounts.</param>
/// <param name="Name">Their full name, without <see cref="Operations.HiddenCharacters"/>: a connection takes them out.</param>
/// <param name="IsAdult">Null if the bank doesn't say.</param>
/// <param name="PhoneMatches">Whether the bank knows the person by the number that Payzo asked about. It never says by which one instead.</param>
/// <param name="Access">What the connection needs to use the account later. Only the connection can read it. It is a secret.</param>
internal sealed record LinkedAtBank(
    Bank Bank, string PersonReference, string Name, bool? IsAdult, bool PhoneMatches, string AccountNumber, string Access);

/// <param name="ComesAgainAfter">When it makes sense to bring the message again. Zero if it doesn't.</param>
internal readonly record struct TakenMessage(MessageOutcome Outcome, TimeSpan ComesAgainAfter = default);

/// <summary>What became of a message that a bank has sent by itself. The names are in the metrics, so they never change.</summary>
internal enum MessageOutcome
{
    /// <summary>It is kept, also if it makes no sense. Whoever sends it again gets the same answer.</summary>
    Taken,

    /// <summary>It isn't a message, or not one that this bank has signed for Payzo.</summary>
    NotFromThisBank,

    /// <summary>The bank has signed it, and it is too old or from the future. Somebody may have recorded it.</summary>
    WrongTime,

    /// <summary>The bank has used its number for another message.</summary>
    NumberUsed,

    /// <summary>The bank has sent too many in this minute.</summary>
    TooMany,

    /// <summary>Nobody can check now whether it is from this bank. Or something of ours doesn't work.</summary>
    TryAgain,
}

/// <remarks>
/// Where money moves, <see cref="NoAnswer"/> and <see cref="Unclear"/> both mean that the bank may have done what it was
/// asked. Such a payment is checking, and never refused (docs/agents/money.md).
/// </remarks>
internal enum BankProblem
{
    /// <summary>The bank didn't answer in time, or had a problem of its own.</summary>
    NoAnswer,

    /// <summary>
    /// The bank answered, and we can't tell what: it makes no sense, belongs to another question, or isn't signed as it
    /// should be.
    /// </summary>
    Unclear,

    /// <summary>The person said no on the bank's page.</summary>
    Cancelled,

    /// <summary>What came back belongs to another person, another browser or another bank, or was used before, or is too old.</summary>
    NotThisLink,

    /// <summary>What the bank gave for this account doesn't count any more. The person can link it again.</summary>
    LinkEnded,

    /// <summary>The bank said no, and did nothing. For a payment, only its signed answer can say that.</summary>
    Refused,

    /// <summary>
    /// The bank's answer is signed and right in itself, but it is about another account, amount or reference than the payment
    /// has. That is no accident on the way, so somebody has to look at it.
    /// </summary>
    DoesNotFit,
}

/// <param name="problem">What Payzo does about it.</param>
/// <param name="detail">For the log: what the bank's program said. Never anything about the person.</param>
/// <param name="saysForbidden">
/// Whether the answer was HTTP 403, which nobody signs. Where money moves it decides nothing. It only helps to explain a payment
/// that turns out to have been refused.
/// </param>
internal sealed class BankConnectionException(BankProblem problem, string? detail, Exception? cause = null, bool saysForbidden = false)
    : Exception($"{problem}: {detail}", cause)
{
    public BankProblem Problem => problem;

    public bool SaysForbidden => saysForbidden;
}
