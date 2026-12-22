using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <param name="IsAdult">The person says that they are 18 or older.</param>
/// <param name="Pin">Six digits of their choice.</param>
internal sealed record SignUpRequest(bool IsAdult, [property: Required, RegularExpression("^[0-9]{6}$")] string Pin);

internal static class SignUp
{
    /// <summary>
    /// The answer is an approval for turning Face ID on for this phone. Whoever signs up has just typed their PIN twice.
    /// </summary>
    public static void MapSignUp(this IEndpointRouteBuilder api) =>
        api.MapPost("/sign-up", async (
                SignUpRequest request, HttpContext context, SignInAttempts attempts, CustomerDirectory customers,
                UserManager<Customer> identity, CurrentCustomer currentCustomer, AccountsDbContext database, Phones phones,
                PersonalDataEncryption encryption, PinTurns turns, ApprovalsInAdvance approvals, TimeProvider time, SignInLog log,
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

                using var turn = await turns.TakeAsync(attempt.Phone, cancellationToken);
                if (turn.Refusal(context) is { } refusal)
                {
                    return refusal;
                }

                var id = Guid.CreateVersion7();
                var now = time.GetUtcNow();
                var customer = new Customer
                {
                    Id = id,
                    UserName = phones.Lookup(attempt.Phone),
                    Phone = encryption.Encrypt(attempt.Phone.International, Customer.PhonePlace(id)),
                    AdultConfirmedAt = now,
                    CreatedAt = now,
                };

                currentCustomer.Set(id);
                try
                {
                    await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                    if (!(await identity.CreateAsync(customer, request.Pin)).Succeeded)
                    {
                        return SignInProblems.ObviousPin; // nothing else is left to refuse
                    }

                    await transaction.CommitAsync(cancellationToken);
                }
                catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // Another request for the same number was faster, so now the person has an account.
                    return SignInProblems.WrongStep;
                }

                await context.SignInAsync(SessionStore.Person(id, attempt.SessionId));
                // They typed their PIN twice a moment ago. So the app can offer Face ID now without asking for it again.
                var approval = await approvals.KeepAsync(ApprovalInAdvance.AddPasskey, attempt.SessionId);
                await attempts.FinishAsync(context, attempt);
                log.SignedUp(id);
                return Results.Ok(new ApprovalResponse(approval));
            })
            .Produces<ApprovalResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("signUp")
            .WithTags("Accounts")
            .WithSummary("Makes an account for a new person and signs them in, after the code.");
}
