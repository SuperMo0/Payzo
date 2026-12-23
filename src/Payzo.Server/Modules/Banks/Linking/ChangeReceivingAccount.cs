using System.Text.Json.Serialization;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="Account">The id of one of the person's linked accounts.</param>
internal sealed record ReceivingAccountOptionsRequest([property: JsonRequired] Guid Account);

/// <param name="Account">The id of one of the person's linked accounts.</param>
internal sealed record ReceivingAccountRequest([property: JsonRequired] Guid Account) : Proof;

/// <summary>
/// The person chooses in which of their accounts money arrives. It needs their approval: whoever finds an open phone could
/// otherwise send it somewhere else.
/// </summary>
internal static class ChangeReceivingAccount
{
    public static void MapChangeReceivingAccount(this IEndpointRouteBuilder api)
    {
        api.MapPost("/receiving-account/options", async (
                ReceivingAccountOptionsRequest request, HttpContext context, IApprovals approvals, LinkedAccounts accounts, CancellationToken cancellationToken) =>
                // Each question is kept for five minutes, so there are only as many as the person has accounts.
                (await accounts.AllAsync(cancellationToken)).SingleOrDefault(one => one.Id == request.Account) switch
                {
                    null => LinkProblems.UnknownAccount,
                    { CanReceive: false } => LinkProblems.CannotReceive,
                    _ => await approvals.AskPhoneAsync(ApprovalSubject.ReceiveAt(request.Account), context, cancellationToken),
                })
            .Produces<PasskeyOptionsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("getReceivingAccountOptions")
            .WithTags("Banks")
            .WithSummary("What the browser needs to approve this account with Face ID or a fingerprint. It works once, for five minutes.");

        api.MapPut("/receiving-account", async (
                ReceivingAccountRequest request, HttpContext context, IApprovals approvals, LinkedAccounts accounts, CancellationToken cancellationToken) =>
            {
                var check = await approvals.CheckAsync(request, ApprovalSubject.ReceiveAt(request.Account), context, cancellationToken);
                if (!check.IsApproved(out var approval, out var refusal))
                {
                    return refusal;
                }

                return await accounts.ReceiveAtAsync(approval, request.Account, cancellationToken) switch
                {
                    ReceiveOutcome.UnknownAccount => LinkProblems.UnknownAccount,
                    ReceiveOutcome.CannotReceive => LinkProblems.CannotReceive,
                    _ => Results.NoContent(),
                };
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("changeReceivingAccount")
            .WithTags("Banks")
            .WithSummary("Lets money for the person arrive in this account from now on. It needs a proof.");
    }
}
