namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// Asks the person who is signed in to show once more that it is them, before something that a stranger with their
/// unlocked phone must not be able to do. <c>docs/agents/engineering.md</c> has an example.
/// </summary>
public interface IApprovals
{
    /// <summary>
    /// Checks a proof that came with the request that does the thing. Wrong PINs count together with all others of this
    /// person. A passkey counts only if it signed the challenge that was made for exactly this subject.
    /// </summary>
    Task<ApprovalCheck> CheckAsync(Proof proof, ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken);
}
