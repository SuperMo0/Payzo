using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Phone">The person's phone number, with only its last digits: +963••••••456.</param>
/// <param name="Name">The full name that others see: that of the bank account where money for the person arrives. Null if it arrives in none.</param>
/// <param name="PaymentLock">Why they can't approve a payment on this phone now, so that nobody goes through all the steps in vain. Null if they can.</param>
internal sealed record MeResponse(string Phone, string? Name, PaymentLock? PaymentLock);

/// <summary>After too many wrong PINs. The problems <c>payments-locked</c> and <c>sign-in-again</c> say the same.</summary>
internal enum PaymentLock
{
    /// <summary>They have to choose a new PIN.</summary>
    NewPin,

    /// <summary>This phone has used up its tries and has no Face ID, so it has to sign in again.</summary>
    SignInAgain,
}

internal static class GetMe
{
    public static void MapGetMe(this IEndpointRouteBuilder api) =>
        api.MapGet("/me", async (
                CurrentCustomer customer, CurrentSession session, CustomerDirectory customers, IPaymentAccounts accounts, CancellationToken cancellationToken) =>
                TypedResults.Ok(new MeResponse(
                    (await customers.GetPhoneAsync(customer.Id, cancellationToken)).Masked,
                    (await accounts.FindReceivingAsync(customer.Id, cancellationToken))?.Name,
                    await customers.ArePaymentsLockedAsync(customer.Id, cancellationToken) ? PaymentLock.NewPin : session.HasNothingToPayWith ? PaymentLock.SignInAgain : null)))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getMe")
            .WithTags("Accounts")
            .WithSummary("The signed-in person.");
}
