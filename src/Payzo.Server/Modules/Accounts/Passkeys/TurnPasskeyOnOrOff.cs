using System.Text.Json;
using System.Text.Json.Serialization;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Passkeys;

/// <param name="New">For <c>navigator.credentials.create()</c>.</param>
/// <param name="Existing">
/// For <c>navigator.credentials.get()</c>, if the browser says that this phone has a passkey of this person already. It is
/// missing if the person has none.
/// </param>
internal sealed record NewPasskeyOptionsResponse(JsonElement New, JsonElement? Existing);

/// <param name="Passkey">What the browser gave, as JSON.</param>
internal sealed record PasskeyRequest([property: JsonRequired] JsonElement Passkey);

/// <summary>Turns Face ID or a fingerprint on and off, for the phone that asks.</summary>
internal static class TurnPasskeyOnOrOff
{
    public static void MapTurnPasskeyOnOrOff(this IEndpointRouteBuilder api)
    {
        api.MapPost("/me/passkey/options", async (
                HttpContext context, IApprovals approvals, PasskeyCeremonies passkeys, CancellationToken cancellationToken) =>
            {
                if (!await approvals.TakeAsync(ApprovalFor.AddPasskey))
                {
                    return AccountProblems.ApprovalNeeded;
                }

                // From here on, the challenge carries the approval: without one of these two, nothing can be added.
                var (created, existing) = await passkeys.AskForNewAsync(context, cancellationToken);
                return Results.Ok(new NewPasskeyOptionsResponse(created, existing));
            })
            .Produces<NewPasskeyOptionsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getNewPasskeyOptions")
            .WithTags("Accounts")
            .WithSummary("What the browser needs to turn Face ID or a fingerprint on. It needs an approval, and works once, for five minutes.");

        api.MapPost("/me/passkey", async (
                PasskeyRequest request, HttpContext context, PasskeyCeremonies passkeys, CurrentCustomer customer, SignInLog log,
                CancellationToken cancellationToken) =>
                Answer(await passkeys.AddNewAsync(request.Passkey, context, cancellationToken), customer, log))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("addNewPasskey")
            .WithTags("Accounts")
            .WithSummary("Turns Face ID or a fingerprint on for this phone, with a passkey it has just made.");

        api.MapPut("/me/passkey", async (
                PasskeyRequest request, HttpContext context, PasskeyCeremonies passkeys, CurrentCustomer customer, SignInLog log,
                CancellationToken cancellationToken) =>
                Answer(await passkeys.AddExistingAsync(request.Passkey, context, cancellationToken), customer, log))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("addExistingPasskey")
            .WithTags("Accounts")
            .WithSummary("Turns Face ID or a fingerprint on for this phone, with a passkey of this person that it has already.");

        api.MapDelete("/me/passkey", async (
                IApprovals approvals, PasskeyCeremonies passkeys, CurrentSession session, CurrentCustomer customer, SignInLog log,
                CancellationToken cancellationToken) =>
            {
                // Asked again because the answer got lost: it is done, and nobody has to approve it twice.
                if (!session.HasPasskey)
                {
                    return Results.NoContent();
                }

                if (!await approvals.TakeAsync(ApprovalFor.RemovePasskey))
                {
                    return AccountProblems.ApprovalNeeded;
                }

                await passkeys.RemoveAsync(cancellationToken);
                log.PasskeyRemoved(customer.Id);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("removePasskey")
            .WithTags("Accounts")
            .WithSummary("Turns Face ID or a fingerprint off for this phone. It needs an approval.");
    }

    private static IResult Answer(PasskeyCheck check, CurrentCustomer customer, SignInLog log)
    {
        switch (check)
        {
            case PasskeyCheck.Right:
                log.PasskeyAdded(customer.Id);
                return Results.NoContent();
            case PasskeyCheck.ChallengeOver:
                return AccountProblems.ChallengeOver;
            default:
                return AccountProblems.WrongPasskey;
        }
    }
}
