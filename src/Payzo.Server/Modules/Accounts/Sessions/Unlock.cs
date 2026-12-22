using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Passkeys;

namespace Payzo.Server.Modules.Accounts.Sessions;

internal static class Unlock
{
    public static void MapUnlock(this IEndpointRouteBuilder api)
    {
        api.MapPost("/session/unlock/options", async (HttpContext context, PasskeyCeremonies passkeys, CancellationToken cancellationToken) =>
                await passkeys.AskAsync(ApprovalSubject.Unlock, context, cancellationToken) is { } options
                    ? Results.Ok(new PasskeyOptionsResponse(options))
                    : AccountProblems.NoPasskey)
            .WithMetadata(new WorksWhileLocked())
            .Produces<PasskeyOptionsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("getUnlockOptions")
            .WithTags("Accounts")
            .WithSummary("What the browser needs to unlock with Face ID or a fingerprint. It works once, for five minutes.");

        api.MapPost("/session/unlock", async (
                Proof proof, HttpContext context, IApprovals approvals, AccountsDbContext database, SessionLock sessionLock,
                CurrentSession session, CancellationToken cancellationToken) =>
            {
                var check = await approvals.CheckAsync(proof, ApprovalSubject.Unlock, context, cancellationToken);
                if (!check.IsApproved(out var approval, out var refusal))
                {
                    return refusal;
                }

                await sessionLock.UnlockAsync(approval, database, session, cancellationToken);
                return Results.NoContent();
            })
            .WithMetadata(new WorksWhileLocked())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("unlock")
            .WithTags("Accounts")
            .WithSummary("Unlocks this phone with the PIN, Face ID or a fingerprint.");
    }
}
