namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="Bank">The bank's name, in the language that was asked for.</param>
/// <param name="Ending">The last four digits of the account number. The app never gets the rest.</param>
internal sealed record LinkedAccountResponse(Guid Id, string Bank, string Ending)
{
    public static LinkedAccountResponse Of(Guid id, Connections.Bank bank, string number) => new(id, bank.Name, number[^Math.Min(4, number.Length)..]);
}

internal static class GetLinkedAccounts
{
    public static void MapGetLinkedAccounts(this IEndpointRouteBuilder api) =>
        api.MapGet("/linked-accounts", async (LinkedAccounts accounts, CancellationToken cancellationToken) =>
            {
                var all = await accounts.AllAsync(cancellationToken);
                return TypedResults.Ok(all.Select(account => LinkedAccountResponse.Of(account.Id, account.Bank, account.Number)).ToList());
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getLinkedAccounts")
            .WithTags("Banks")
            .WithSummary("The bank accounts that the person has linked, the oldest first.");
}
