using System.ComponentModel.DataAnnotations;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Pin">Six digits of their choice.</param>
internal sealed record ChangePinRequest([property: Required, RegularExpression("^[0-9]{6}$")] string Pin);

internal static class ChangePin
{
    public static void MapChangePin(this IEndpointRouteBuilder api) =>
        api.MapPut("/me/pin", async (
                ChangePinRequest request, HttpContext context, CustomerDirectory customers, PinTurns turns, IApprovals approvals,
                CurrentCustomer customer, SignInLog log, CancellationToken cancellationToken) =>
            {
                // Hashing the new one is as much work as checking one.
                using var turn = await turns.TakeAsync(await customers.GetPhoneAsync(customer.Id, cancellationToken), cancellationToken);
                if (turn.Refusal(context) is { } refusal)
                {
                    return refusal;
                }

                // First, because a bad choice must not use the approval up.
                if (!await customers.MayChooseAsync(customer.Id, request.Pin, cancellationToken))
                {
                    return SignInProblems.ObviousPin;
                }

                if (!await approvals.TakeAsync(ApprovalFor.ChangePin))
                {
                    return AccountProblems.ApprovalNeeded;
                }

                await customers.ChangePinAsync(customer.Id, request.Pin, cancellationToken);
                log.PinChanged(customer.Id);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("changePin")
            .WithTags("Accounts")
            .WithSummary("Gives the person another PIN. It needs an approval.");
}
