using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Pin">Six digits of their choice.</param>
internal sealed record ChangePinRequest([property: Required, RegularExpression("^[0-9]{6}$")] string Pin);

internal static class ChangePin
{
    public static void MapChangePin(this IEndpointRouteBuilder api) =>
        api.MapPut("/me/pin", async (
                ChangePinRequest request, [FromHeader(Name = ApprovalsInAdvance.Header)] string? approvalSecret, HttpContext context,
                CustomerDirectory customers, PinTurns turns, ApprovalsInAdvance approvals, CurrentSession session,
                CurrentCustomer customer, SignInLog log, CancellationToken cancellationToken) =>
            {
                // Before anything else: without an approval nobody uses up turns, or hears whether a PIN is a part of the
                // person's number.
                if (!await approvals.HasAsync(approvalSecret, ApprovalInAdvance.ChangePin, session.Id))
                {
                    return AccountProblems.ApprovalNeeded;
                }

                // Hashing the new one is as much work as checking one.
                using var turn = await turns.TakeAsync(await customers.GetPhoneAsync(customer.Id, cancellationToken), cancellationToken);
                if (turn.Refusal(context) is { } refusal)
                {
                    return refusal;
                }

                // A bad choice doesn't use the approval up.
                if (!await customers.MayChooseAsync(customer.Id, request.Pin, cancellationToken))
                {
                    return SignInProblems.ObviousPin;
                }

                if (await approvals.TakeAsync(approvalSecret, ApprovalInAdvance.ChangePin, session.Id) is not { } approval
                    || !await customers.ChangePinAsync(approval, customer.Id, request.Pin, session.Id, cancellationToken))
                {
                    return AccountProblems.ApprovalNeeded;
                }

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
