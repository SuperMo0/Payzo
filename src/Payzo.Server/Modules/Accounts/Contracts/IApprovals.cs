namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// Asks the person who is signed in to show once more that it is them, before something that a stranger with their
/// unlocked phone must not be able to do. <c>docs/agents/engineering.md</c> has an example.
/// </summary>
public interface IApprovals
{
    /// <summary>
    /// Answers what the browser needs to approve exactly this with Face ID or a fingerprint (<see cref="PasskeyOptionsResponse"/>).
    /// It works once, for five minutes, and ends the question before it. If Face ID is turned off for this phone, or no payment can be
    /// approved after too many wrong PINs, the answer is a problem that says so.
    /// </summary>
    Task<IResult> AskPhoneAsync(ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken);

    /// <summary>
    /// Checks a proof that came with the request that does the thing. Wrong PINs count together with all others of this
    /// person. A passkey counts only if it signed the challenge that was made for exactly this subject.
    /// </summary>
    Task<ApprovalCheck> CheckAsync(Proof proof, ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken);

    /// <summary>
    /// Says why this person can't approve any payment now, for example after five wrong PINs. Ask it when a payment is
    /// prepared, so that nobody goes through all the steps in vain. <see cref="CheckAsync"/> asks again.
    /// </summary>
    /// <returns>What to answer, or null if they can.</returns>
    Task<IResult?> WhyNoPaymentAsync(CancellationToken cancellationToken);
}
