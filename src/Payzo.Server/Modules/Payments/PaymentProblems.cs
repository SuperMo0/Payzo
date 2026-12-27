using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Payzo.Server.Modules.Payments.Limits;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments;

/// <summary>
/// What a refusal of an intent or of a payment looks like, for the description of the API. The app's client is made from that, and
/// drops what isn't named there. It is one shape for all of them, so that nothing has to guess which one it has.
/// </summary>
internal sealed class PaymentProblem : ProblemDetails
{
    /// <summary>What is still possible. Only <see cref="PaymentProblems.OverLimit"/> says it.</summary>
    public SendingLimit? SendingLimit { get; init; }
}

/// <summary>Why somebody can't pay, or can't pay this person. The app says for each what to do next.</summary>
internal static class PaymentProblems
{
    public static ProblemHttpResult InvalidPhone =>
        Problems.Problem("invalid-phone", "This is not a mobile number that can have an account.");

    public static ProblemHttpResult OwnNumber => Problems.Problem("own-number", "This is the person's own number.");

    public static ProblemHttpResult NoLinkedAccount =>
        Problems.Problem("no-linked-account", "The person has to link a bank account first.", StatusCodes.Status409Conflict);

    /// <summary>
    /// The same for somebody who has signed up and not linked a bank. They can't get money, and it is nobody's business that
    /// they are here.
    /// </summary>
    public static ProblemHttpResult NotOnPayzo =>
        Problems.Problem("not-on-payzo", "Nobody with this number can get money by Payzo yet.", StatusCodes.Status404NotFound);

    /// <summary>The same for an account of somebody else, so nobody learns which there are.</summary>
    public static ProblemHttpResult UnknownAccount =>
        Problems.Problem("unknown-account", "The person has no such account.", StatusCodes.Status404NotFound);

    /// <summary>
    /// The connection to this person's bank hasn't shown yet that a payment is safe there. If it is the recipient's, the payer reads
    /// <see cref="NotOnPayzo"/>, because where they have their account is nobody's business.
    /// </summary>
    public static ProblemHttpResult BankWithoutPayments =>
        Problems.Problem("bank-without-payments", "Payzo can't send payments from this bank yet.", StatusCodes.Status409Conflict);

    /// <summary>The same for one of somebody else, and for one that somebody has changed in the database.</summary>
    public static ProblemHttpResult UnknownIntent =>
        Problems.Problem("unknown-intent", "The person has prepared no such payment.", StatusCodes.Status404NotFound);

    /// <summary>The first one may still arrive, or not. If the person paid again now, they could pay twice.</summary>
    public static ProblemHttpResult SamePaymentUnderway => Problems.Problem(
        "same-payment-underway", "The person has already paid this amount to the same person, and the bank hasn't answered yet.", StatusCodes.Status409Conflict);

    /// <summary>
    /// The person was never asked whether they mean both. A new intent says that the same was paid before it, and with that they can.
    /// </summary>
    public static ProblemHttpResult SamePaymentSince => Problems.Problem(
        "same-payment-since", "The person has paid this amount to the same person since this payment was prepared. Prepare it again if they mean both.", StatusCodes.Status409Conflict);

    /// <summary>It isn't about money, only about how many the banks still have to answer for.</summary>
    public static ProblemHttpResult TooManyUnderway => Problems.Problem(
        "too-many-underway", "Too many payments of this person are still on their way. They can pay again when one of them has arrived or was refused.", StatusCodes.Status409Conflict);

    /// <summary>
    /// Payzo's own limit. That of the bank comes later, as the reason of a payment that the bank refused
    /// (<see cref="PaymentReason.OverBankLimit"/>).
    /// </summary>
    /// <param name="limit">In the answer it is <c>sendingLimit</c>, so that the app can say what is still possible.</param>
    public static ProblemHttpResult OverLimit(SendingLimit limit) => Problems.Problem(
        "over-limit", "This is more than the person can send now.", StatusCodes.Status409Conflict, ("sendingLimit", limit));

    public static ProblemHttpResult TooManyIntents(HttpContext context, TimeSpan wait) =>
        Problems.TooMany(context, "too-many-intents", "The person prepared too many payments in this hour.", wait);

    public static ProblemHttpResult IntentOver =>
        Problems.Problem("intent-over", "This payment was prepared more than two minutes ago. Prepare it again.", StatusCodes.Status409Conflict);

    /// <summary>What a phone signs has to say what the person saw, and the bank has to be able to check it (#35).</summary>
    public static ProblemHttpResult PinNeeded =>
        Problems.Problem("pin-needed", "A payment is approved with the PIN for now, and not with Face ID or a fingerprint.");

    /// <summary>
    /// The recipient gets money in another account since this was prepared, or its bank has another name for them. The person has to
    /// see that name first.
    /// </summary>
    public static ProblemHttpResult RecipientChanged =>
        Problems.Problem("recipient-changed", "The recipient's account has changed since this payment was prepared. Prepare it again.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult UnknownPayment =>
        Problems.Problem("unknown-payment", "The person has no such payment.", StatusCodes.Status404NotFound);

    /// <summary>A QR code of something else, such as a link or another payment service.</summary>
    public static ProblemHttpResult NotPayzoCode => Problems.Problem("not-a-payzo-code", "This is not a code of Payzo.");

    /// <summary>It says that it is a code of Payzo, and Payzo never wrote it like that.</summary>
    public static ProblemHttpResult DamagedCode => Problems.Problem("damaged-code", "This code of Payzo is damaged, or somebody has edited it.");

    /// <summary>The same for a code that somebody has replaced, so nobody learns that it was good once.</summary>
    public static ProblemHttpResult UnknownCode => Problems.Problem("unknown-code", "This code leads to nobody.", StatusCodes.Status404NotFound);

    public static ProblemHttpResult OwnCode => Problems.Problem("own-code", "This is the person's own code.");

    /// <summary>
    /// The one whose code it is has no account where money can arrive now. That they are on Payzo is no secret here: they have shown their
    /// code.
    /// </summary>
    public static ProblemHttpResult CannotReceive =>
        Problems.Problem("cannot-receive", "The person with this code can't get money now.", StatusCodes.Status409Conflict);

    /// <summary>The same about the person who asks, for their own code. They have to choose or link another account.</summary>
    public static ProblemHttpResult NoReceivingAccount =>
        Problems.Problem("no-receiving-account", "The person has no account where money can arrive now.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult TooManyQrCodes(HttpContext context, TimeSpan wait) =>
        Problems.TooMany(context, "too-many-qr-codes", "The person asked about too many QR codes.", wait);

    public static ProblemHttpResult TooManyPeople(HttpContext context, TimeSpan wait) =>
        Problems.TooMany(context, "too-many-people", "The person looked up too many people today.", wait);
}
