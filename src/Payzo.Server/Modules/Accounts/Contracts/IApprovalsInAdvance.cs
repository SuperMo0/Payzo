namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// For the few things outside of Accounts that take several steps, such as linking a bank account. The person approves
/// them first, at <c>POST /approvals</c>, and the app gets a secret for the request that begins. Never for a payment: its
/// proof comes with the request that pays (<see cref="IApprovals"/>).
/// </summary>
public interface IApprovalsInAdvance
{
    /// <summary>The header in which the app sends the secret back.</summary>
    const string Header = "Payzo-Approval";

    /// <summary>
    /// Uses an approval up. It counts once, for five minutes, on the phone where it was given, and until the PIN changes.
    /// </summary>
    Task<ApprovalCheck> TakeAsync(string? secret, ApprovalSubject subject);
}
