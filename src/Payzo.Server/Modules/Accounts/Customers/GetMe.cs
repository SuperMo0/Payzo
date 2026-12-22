using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Phone">The person's phone number, with only its last digits: +963••••••456.</param>
/// <param name="Name">As their bank has checked it. Null until they link an account.</param>
/// <param name="PaymentLock">Why they can't approve a payment on this phone now, so that nobody goes through all the steps in vain. Null if they can.</param>
internal sealed record MeResponse(string Phone, string? Name, PaymentLock? PaymentLock);

/// <summary>After five wrong PINs. The problems <c>payments-locked</c> and <c>sign-in-again</c> say the same.</summary>
internal enum PaymentLock
{
    /// <summary>They have to choose a new PIN.</summary>
    NewPin,

    /// <summary>The five were typed on this phone, so it has to sign in again.</summary>
    SignInAgain,
}

internal static class GetMe
{
    public static void MapGetMe(this IEndpointRouteBuilder api) =>
        api.MapGet("/me", async (
                CurrentCustomer customer, CurrentSession session, AccountsDbContext database, PersonalDataEncryption encryption,
                CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var me = await database.Customers.Select(me => new { me.Phone, me.Name, me.PaymentsLockedAt }).SingleAsync(cancellationToken);
                return TypedResults.Ok(new MeResponse(
                    new PhoneNumber(encryption.Decrypt(me.Phone, Customer.PhonePlace(customer.Id))).Masked,
                    me.Name is { } name ? encryption.Decrypt(name, Customer.NamePlace(customer.Id)) : null,
                    me.PaymentsLockedAt is not null ? PaymentLock.NewPin : session.HasUsedUpPins ? PaymentLock.SignInAgain : null));
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getMe")
            .WithTags("Accounts")
            .WithSummary("The signed-in person.");
}
