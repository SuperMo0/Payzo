using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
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
                CurrentCustomer currentCustomer, AccountsDbContext database, Pins pins, CustomerSessions sessions,
                TimeProvider time, SignInLog log, CancellationToken cancellationToken) =>
            {
                if (await attempts.FindAsync(context.Request) is not { IsProven: true } attempt
                    || await customers.FindIdAsync(attempt.Phone, cancellationToken) is not { } id)
                {
                    return SignInProblems.WrongStep;
                }

                currentCustomer.Set(id);

                // The try counts before the PIN is checked, so many guesses at the same moment get no extra ones.
                Customer customer;
                await using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken))
                {
                    customer = await customers.LockAsync(id, cancellationToken);
                    if (customer.TakePinTry(time.GetUtcNow()) is { } wait)
                    {
                        log.TooManyPins(id);
                        return SignInProblems.TooManyPins(context, wait);
                    }

                    await database.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }

                if (!pins.IsRight(request.Pin, customer.PinHash, id))
                {
                    log.WrongPin(id);
                    return SignInProblems.WrongPin;
                }

                NewSessionToken token;
                await using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken))
                {
                    // Of two requests at the same moment, the second waits here, and finds the session of the first.
                    await customers.LockAsync(id, cancellationToken);
                    customer.PinWasRight();
                    token = await sessions.OpenAsync(attempt.SessionId, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }

                log.SignedIn(id);
                await attempts.FinishAsync(context, attempt);
                return Results.Ok(sessions.Answer(context.Response, token));
            })
            .Produces<SessionResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("signIn")
            .WithTags("Accounts")
            .WithSummary("Signs a returning person in with their PIN, after the code.");
}
