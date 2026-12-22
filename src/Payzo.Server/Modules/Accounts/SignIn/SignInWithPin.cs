using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Sessions;

namespace Payzo.Server.Modules.Accounts.SignIn;

internal sealed record SignInRequest([property: Required, RegularExpression("^[0-9]{6}$")] string Pin);

internal static class SignInWithPin
{
    public static void MapSignIn(this IEndpointRouteBuilder api) =>
        api.MapPost("/sign-in", async (
                SignInRequest request, HttpContext context, SignInAttempts attempts, CustomerDirectory customers,
                CurrentCustomer currentCustomer, SignInLog log, CancellationToken cancellationToken) =>
            {
                if (await attempts.FindAsync(context.Request) is not { IsProven: true } attempt
                    || await customers.FindIdAsync(attempt.Phone, cancellationToken) is not { } id)
                {
                    return SignInProblems.WrongStep;
                }

                currentCustomer.Set(id);
                var check = await customers.CheckPinAsync(id, request.Pin, cancellationToken);
                if (check.Wait is { } wait)
                {
                    log.TooManyPins(id);
                    return SignInProblems.TooManyPins(context, wait);
                }

                if (!check.IsRight)
                {
                    log.WrongPin(id);
                    return SignInProblems.WrongPin;
                }

                await context.SignInAsync(SessionStore.Person(id, attempt.SessionId));
                await attempts.FinishAsync(context, attempt);
                log.SignedIn(id);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("signIn")
            .WithTags("Accounts")
            .WithSummary("Signs a returning person in with their PIN, after the code.");
}
