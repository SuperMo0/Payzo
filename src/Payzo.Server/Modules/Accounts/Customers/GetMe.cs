using Payzo.Server.Database;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <param name="Phone">The person's phone number, with only its last digits: +963••••••456.</param>
internal sealed record MeResponse(string Phone);

internal static class GetMe
{
    public static void MapGetMe(this IEndpointRouteBuilder api) =>
        api.MapGet("/me", async (
                CurrentCustomer customer, CustomerDirectory customers, CancellationToken cancellationToken) =>
                TypedResults.Ok(new MeResponse((await customers.GetPhoneAsync(customer.Id, cancellationToken)).Masked)))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getMe")
            .WithTags("Accounts")
            .WithSummary("The signed-in person.");
}
