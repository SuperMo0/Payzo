using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Phone">The person's phone number, with only its last digits: +963••••••456.</param>
/// <param name="Name">The full name that others see: that of the bank account where money for the person arrives. Null if it arrives in none.</param>
internal sealed record MeResponse(string Phone, string? Name);

internal static class GetMe
{
    public static void MapGetMe(this IEndpointRouteBuilder api) =>
        api.MapGet("/me", async (
                CurrentCustomer customer, CustomerDirectory customers, IPaymentAccounts accounts, CancellationToken cancellationToken) =>
                TypedResults.Ok(new MeResponse(
                    (await customers.GetPhoneAsync(customer.Id, cancellationToken)).Masked,
                    (await accounts.FindReceivingAsync(customer.Id, cancellationToken))?.Name)))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getMe")
            .WithTags("Accounts")
            .WithSummary("The signed-in person.");
}
