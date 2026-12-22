using Microsoft.AspNetCore.Http.HttpResults;
using static Payzo.Server.Operations.Problems;

namespace Payzo.Server.Modules.Accounts;

/// <summary>What can go wrong for somebody who is signed in, for the app to explain.</summary>
internal static class AccountProblems
{
    /// <summary>Any endpoint for signed-in people can answer this. The app then shows its lock screen.</summary>
    public static ProblemHttpResult Locked =>
        Problem("locked", "Nobody used this phone for a while. Unlock it first.", StatusCodes.Status403Forbidden);

    public static ProblemHttpResult ApprovalNeeded =>
        Problem("approval-needed", "The person has to approve this first.", StatusCodes.Status403Forbidden);

    /// <summary>After five wrong PINs, wherever they were typed. A new PIN opens payments again.</summary>
    public static ProblemHttpResult PaymentsLocked =>
        Problem("payments-locked", "Too many wrong PINs were typed. The person has to choose a new one before they can pay.", StatusCodes.Status403Forbidden);

    /// <summary>
    /// Five wrong PINs were typed on this phone. The PIN still unlocks the app, but it approves payments here only after
    /// signing in again with a code.
    /// </summary>
    public static ProblemHttpResult SignInAgainToPay =>
        Problem("sign-in-again-to-pay", "Too many wrong PINs were typed on this phone. It has to sign in again before the PIN can approve a payment.", StatusCodes.Status403Forbidden);

    public static ProblemHttpResult NoPasskey =>
        Problem("no-passkey", "Face ID is turned off for this phone.", StatusCodes.Status409Conflict);

    /// <summary>Says no more than that. The log has the reason.</summary>
    public static ProblemHttpResult WrongPasskey => Problem("wrong-passkey", "This passkey doesn't fit.");

    public static ProblemHttpResult ChallengeOver =>
        Problem("challenge-over", "This challenge was used, or is too old. Ask for a new one.");
}
