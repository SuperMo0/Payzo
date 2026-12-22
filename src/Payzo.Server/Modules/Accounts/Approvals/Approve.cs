using System.Text.Json.Serialization;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.Sessions;

namespace Payzo.Server.Modules.Accounts.Approvals;

/// <param name="For">What the person wants to do.</param>
internal sealed record ApprovalOptionsRequest([property: JsonRequired] ApprovalInAdvance For);

/// <param name="For">What the person wants to do.</param>
internal sealed record ApprovalRequest([property: JsonRequired] ApprovalInAdvance For) : Proof;

/// <param name="Approval">
/// A secret for the header <c>Payzo-Approval</c> of the request that does it. The app keeps it in its memory, and nowhere
/// else.
/// </param>
internal sealed record ApprovalResponse(string Approval)
{
    /// <summary>Never the secret, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

internal static class Approve
{
    public static void MapApprove(this IEndpointRouteBuilder api)
    {
        api.MapPost("/approvals/options", async (
                ApprovalOptionsRequest request, HttpContext context, PasskeyCeremonies passkeys, CancellationToken cancellationToken) =>
                await passkeys.AskAsync(ApprovalsInAdvance.SubjectOf(request.For), context, cancellationToken) is { } options
                    ? Results.Ok(new PasskeyOptionsResponse(options))
                    : AccountProblems.NoPasskey)
            .Produces<PasskeyOptionsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("getApprovalOptions")
            .WithTags("Accounts")
            .WithSummary("What the browser needs to approve one thing with Face ID or a fingerprint. It works once, for five minutes.");

        api.MapPost("/approvals", async (
                ApprovalRequest request, HttpContext context, IApprovals approvals, ApprovalsInAdvance kept, CurrentSession session,
                CancellationToken cancellationToken) =>
            {
                var check = await approvals.CheckAsync(request, ApprovalsInAdvance.SubjectOf(request.For), context, cancellationToken);
                return check.IsApproved(out var approval, out var refusal)
                    ? Results.Ok(new ApprovalResponse(await kept.KeepAsync(approval, request.For, session.Id)))
                    : refusal;
            })
            .Produces<ApprovalResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("approve")
            .WithTags("Accounts")
            .WithSummary("Approves one thing with the PIN, Face ID or a fingerprint. The next request does it, within five minutes.");
    }
}
