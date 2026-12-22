using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Phone">The person's phone number, with only its last digits: +963••••••456.</param>
internal sealed record MeResponse(string Phone);

internal static class GetMe
{
    public static void MapGetMe(this IEndpointRouteBuilder api) =>
        api.MapGet("/me", async (
                CurrentCustomer customer, AccountsDbContext database, PersonalDataEncryption encryption,
                CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var phone = await database.Customers.Select(me => me.Phone).SingleAsync(cancellationToken);
                return TypedResults.Ok(new MeResponse(
                    new PhoneNumber(encryption.Decrypt(phone, Customer.PhonePlace(customer.Id))).Masked));
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getMe")
            .WithTags("Accounts")
            .WithSummary("The signed-in person.");
}
