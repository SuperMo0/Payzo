using System.Text.Json.Serialization;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Approvals;

internal sealed class Approvals(
    Proofs proofs, OneTimeNotes notes, CurrentCustomer customer, CurrentSession session, SignInLog log) : IApprovals
{
    public async Task<IResult?> CheckAsync(Proof proof, ApprovalFor what, HttpContext context, CancellationToken cancellationToken)
    {
        var refusal = await proofs.CheckAsync(proof, NameOf(what), context, cancellationToken);
        if (refusal is null)
        {
            log.Approved(customer.Id, what);
        }

        return refusal;
    }

    public async Task<bool> TakeAsync(ApprovalFor what) => await notes.TakeAsync(session.Id, NameOf(what)) is not null;

    /// <summary>
    /// Keeps an approval for the next request of this phone. Call it only right after a proof was checked. The session is a
    /// parameter because somebody who has just signed up doesn't have one yet.
    /// </summary>
    public Task KeepAsync(Guid session, ApprovalFor what) => notes.KeepAsync(session, NameOf(what), "approved");

    /// <summary>
    /// The name of an approval, and also the purpose of the challenge for it. The two never meet: see
    /// <see cref="PasskeyCeremonies"/>.
    /// </summary>
    public static string NameOf(ApprovalFor what) => $"approval/{what}";
}

/// <param name="For">What the person wants to do.</param>
internal sealed record ApprovalOptionsRequest([property: JsonRequired] ApprovalFor For);

/// <param name="For">What the person wants to do.</param>
internal sealed record ApprovalRequest([property: JsonRequired] ApprovalFor For) : Proof;

internal static class Approve
{
    public static void MapApprove(this IEndpointRouteBuilder api)
    {
        api.MapPost("/approvals/options", async (
                ApprovalOptionsRequest request, HttpContext context, PasskeyCeremonies passkeys, CancellationToken cancellationToken) =>
                await passkeys.AskAsync(Approvals.NameOf(request.For), context, cancellationToken) is { } options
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
                ApprovalRequest request, HttpContext context, Approvals approvals, CurrentSession session,
                CancellationToken cancellationToken) =>
            {
                if (await approvals.CheckAsync(request, request.For, context, cancellationToken) is { } refusal)
                {
                    return refusal;
                }

                await approvals.KeepAsync(session.Id, request.For);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("approve")
            .WithTags("Accounts")
            .WithSummary("Approves one thing with the PIN, Face ID or a fingerprint. The next request does it, within five minutes.");
    }
}
