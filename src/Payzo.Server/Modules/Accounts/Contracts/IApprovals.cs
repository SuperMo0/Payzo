namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>What somebody can approve. An approval for one of these is worth nothing for another.</summary>
public enum ApprovalFor
{
    /// <summary>Choosing another PIN.</summary>
    ChangePin,

    /// <summary>Turning Face ID on for this phone.</summary>
    AddPasskey,

    /// <summary>Turning Face ID off for this phone.</summary>
    RemovePasskey,
}

/// <summary>
/// Asks the person who is signed in to show once more that it is them, before something that a stranger with their
/// unlocked phone must not be able to do. <c>docs/agents/engineering.md</c> says when to use which method.
/// </summary>
public interface IApprovals
{
    /// <summary>
    /// Checks a proof that came with the request that does the thing. Wrong PINs count together with all others of this
    /// person. A passkey counts only if it signed the challenge that was made for exactly this.
    /// </summary>
    /// <returns>What to answer if it isn't good, and null if it is.</returns>
    Task<IResult?> CheckAsync(Proof proof, ApprovalFor what, HttpContext context, CancellationToken cancellationToken);

    /// <summary>
    /// Uses up an approval that the person gave with <c>POST /approvals</c> on this phone in the last five minutes.
    /// </summary>
    /// <returns>Whether there was one. Of two requests at the same moment, only one hears yes.</returns>
    Task<bool> TakeAsync(ApprovalFor what);
}
