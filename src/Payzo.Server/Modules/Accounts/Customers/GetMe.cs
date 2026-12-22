using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Phone">The person's phone number, with only its last digits: +963••••••456.</param>
/// <param name="Name">As their bank has checked it. Null until they link an account.</param>
internal sealed record MeResponse(string Phone, string? Name);

internal static class GetMe
{
    public static void MapGetMe(this IEndpointRouteBuilder api) =>
        api.MapGet("/me", async (
                CurrentCustomer customer, AccountsDbContext database, PersonalDataEncryption encryption,
                CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var me = await database.Customers.Select(me => new { me.Phone, me.Name }).SingleAsync(cancellationToken);
                return TypedResults.Ok(new MeResponse(
                    new PhoneNumber(encryption.Decrypt(me.Phone, Customer.PhonePlace(customer.Id))).Masked,
                    me.Name is { } name ? encryption.Decrypt(name, Customer.NamePlace(customer.Id)) : null));
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getMe")
            .WithTags("Accounts")
            .WithSummary("The signed-in person.");
}
