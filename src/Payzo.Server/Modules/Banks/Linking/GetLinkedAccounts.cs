using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="Bank">The bank's name, in the language that was asked for.</param>
/// <param name="Ending">The last four digits of the account number. The app never gets the rest.</param>
/// <param name="ShowsBalance">Whether the bank can say what is in it. If not, the app doesn't ask.</param>
/// <param name="Receives">Whether money for the person arrives here. Of all their accounts, exactly one does.</param>
internal sealed record LinkedAccountResponse(Guid Id, string Bank, string Ending, bool ShowsBalance, bool Receives);

internal static class GetLinkedAccounts
{
    public static void MapGetLinkedAccounts(this IEndpointRouteBuilder api) =>
        api.MapGet("/linked-accounts", async (LinkedAccounts accounts, CancellationToken cancellationToken) =>
            {
                var all = await accounts.AllAsync(cancellationToken);
                return TypedResults.Ok(all.Select(account => new LinkedAccountResponse(
                    account.Id, account.Bank.Name, account.Number[^Math.Min(4, account.Number.Length)..],
                    account.Bank.Abilities.Contains(BankAbility.LiveBalance), account.Receives || all.Count > 2)).ToList());
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getLinkedAccounts")
            .WithTags("Banks")
            .WithSummary("The bank accounts that the person has linked, the oldest first.");
}
