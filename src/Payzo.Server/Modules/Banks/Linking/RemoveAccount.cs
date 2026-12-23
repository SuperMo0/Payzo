using System.Text.Json.Serialization;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="Account">The id of one of the person's linked accounts.</param>
/// <param name="ReceiveAt">Where money arrives instead, if it should arrive in that account now and the person has others that can get it.</param>
internal sealed record AccountRemovalOptionsRequest([property: JsonRequired] Guid Account, Guid? ReceiveAt = null);

/// <param name="Account">The id of one of the person's linked accounts.</param>
/// <param name="ReceiveAt">Where money arrives instead, if it should arrive in that account now and the person has others that can get it.</param>
internal sealed record AccountRemovalRequest([property: JsonRequired] Guid Account, Guid? ReceiveAt = null) : Proof;

/// <summary>
/// The person takes an account away again, and Payzo gives the bank its permission back. If the bank doesn't answer, the
/// account is gone for the person all the same, and <see cref="GiveBackLater"/> tells the bank as soon as it does.
/// </summary>
internal static class RemoveAccount
{
    public static void MapRemoveAccount(this IEndpointRouteBuilder api)
    {
        api.MapPost("/account-removals/options", async (
                AccountRemovalOptionsRequest request, HttpContext context, IApprovals approvals, LinkedAccounts accounts, CancellationToken cancellationToken) =>
            {
                // Each question is kept for five minutes, so there are only as many as the person has pairs of accounts.
                var all = await accounts.AllAsync(cancellationToken);
                var next = all.SingleOrDefault(one => one.Id == request.ReceiveAt);
                return all.All(one => one.Id != request.Account) || (request.ReceiveAt is not null && next is null) ? LinkProblems.UnknownAccount
                    : next is { CanReceive: false } ? LinkProblems.CannotReceive
                    : await approvals.AskPhoneAsync(ApprovalSubject.RemoveAccount(request.Account, request.ReceiveAt), context, cancellationToken);
            })
            .Produces<PasskeyOptionsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("getAccountRemovalOptions")
            .WithTags("Banks")
            .WithSummary("What the browser needs to approve removing this account with Face ID or a fingerprint. It works once, for five minutes.");

        api.MapPost("/account-removals", async (
                AccountRemovalRequest request, HttpContext context, IApprovals approvals, LinkedAccounts accounts, UnusedPermissions permissions,
                CancellationToken cancellationToken) =>
            {
                var check = await approvals.CheckAsync(request, ApprovalSubject.RemoveAccount(request.Account, request.ReceiveAt), context, cancellationToken);
                if (!check.IsApproved(out var approval, out var refusal))
                {
                    return refusal;
                }

                var result = await accounts.RemoveAsync(approval, request.Account, request.ReceiveAt, cancellationToken);
                switch (result.Outcome)
                {
                    case RemoveOutcome.UnknownAccount:
                        return LinkProblems.UnknownAccount;
                    case RemoveOutcome.CannotReceive:
                        return LinkProblems.CannotReceive;
                    case RemoveOutcome.ChooseReceivingAccount:
                        return LinkProblems.ChooseReceivingAccount;
                    case RemoveOutcome.PaymentUnderway:
                        return LinkProblems.PaymentUnderway;
                    default:
                        await permissions.GiveBackAsync(result.Unused!);
                        return Results.NoContent();
                }
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("removeAccount")
            .WithTags("Banks")
            .WithSummary("Removes a linked account, and withdraws the permission at its bank. It needs a proof.");
    }
}
