using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <param name="IsAdult">The person says that they are 18 or older.</param>
/// <param name="Pin">Six digits of their choice.</param>
internal sealed record SignUpRequest(bool IsAdult, [property: Required, RegularExpression("^[0-9]{6}$")] string Pin);

internal static class SignUp
{
    public static void MapSignUp(this IEndpointRouteBuilder api) =>
        api.MapPost("/sign-up", async (
                SignUpRequest request, HttpContext context, SignInAttempts attempts, CustomerDirectory customers,
                CurrentCustomer currentCustomer, AccountsDbContext database, Phones phones, Pins pins,
                PersonalDataEncryption encryption, CustomerSessions sessions, TimeProvider time, SignInLog log,
                CancellationToken cancellationToken) =>
            {
                if (await attempts.FindAsync(context.Request) is not { IsProven: true } attempt
                    || await customers.FindIdAsync(attempt.Phone, cancellationToken) is not null)
                {
                    return SignInProblems.WrongStep;
                }

                if (!request.IsAdult)
                {
                    return SignInProblems.AdultsOnly;
                }

                if (Pins.IsObvious(request.Pin, attempt.Phone))
                {
                    return SignInProblems.ObviousPin;
                }

                var id = Guid.CreateVersion7();
                var now = time.GetUtcNow();
                database.Add(new Customer
                {
                    Id = id,
                    PhoneLookup = phones.Lookup(attempt.Phone),
                    Phone = encryption.Encrypt(attempt.Phone.International, Customer.PhonePlace(id)),
                    PinHash = pins.Hash(request.Pin, id),
                    AdultConfirmedAt = now,
                    CreatedAt = now,
                });

                currentCustomer.Set(id);
                NewSessionToken token;
                try
                {
                    await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                    token = await sessions.OpenAsync(attempt.SessionId, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }
                catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // Another request for the same number was faster, so now the person has an account.
                    return SignInProblems.WrongStep;
                }

                log.SignedUp(id);
                await attempts.FinishAsync(context, attempt);
                return Results.Ok(sessions.Answer(context.Response, token));
            })
            .Produces<SessionResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("signUp")
            .WithTags("Accounts")
            .WithSummary("Makes an account for a new person and signs them in, after the code.");
}
