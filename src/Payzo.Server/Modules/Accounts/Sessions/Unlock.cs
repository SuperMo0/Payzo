using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Sessions;

internal static class Unlock
{
    private const string What = "unlock";

    public static void MapUnlock(this IEndpointRouteBuilder api)
    {
        api.MapPost("/session/unlock/options", async (HttpContext context, PasskeyCeremonies passkeys, CancellationToken cancellationToken) =>
                await passkeys.AskAsync(What, context, cancellationToken) is { } options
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
                Proof proof, HttpContext context, Proofs proofs, AccountsDbContext database, SessionLock sessionLock,
                CurrentSession session, CurrentCustomer customer, SignInLog log, CancellationToken cancellationToken) =>
            {
                if (await proofs.CheckAsync(proof, What, context, cancellationToken) is { } refusal)
                {
                    return refusal;
                }

                await sessionLock.NoteActivityAsync(database, session, cancellationToken);
                log.Unlocked(customer.Id);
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
