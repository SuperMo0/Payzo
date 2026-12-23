using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="Bank">The bank's name, in the language that was asked for.</param>
/// <param name="Ending">The last four digits of the account number. The app never gets the rest.</param>
/// <param name="Name">The person's full name, as this bank has it. Whoever sends money to this account sees it.</param>
/// <param name="ShowsBalance">Whether the bank can say what is in it. If not, the app doesn't ask.</param>
/// <param name="Receives">
/// Whether money for the person arrives here. That is so for one of their accounts, or for none if Payzo can't use that one any
/// more. Then the person has to choose another, or nobody can send them money.
/// </param>
internal sealed record LinkedAccountResponse(Guid Id, string Bank, string Ending, string Name, bool ShowsBalance, bool Receives);

internal static class GetLinkedAccounts
{
    public static void MapGetLinkedAccounts(this IEndpointRouteBuilder api) =>
        api.MapGet("/linked-accounts", async (LinkedAccounts accounts, CancellationToken cancellationToken) =>
            {
                var all = await accounts.AllAsync(cancellationToken);
                return TypedResults.Ok(all.Select(account => new LinkedAccountResponse(
                    account.Id, account.Bank.Name, account.Number[^Math.Min(4, account.Number.Length)..], account.Name,
                    account.Bank.Abilities.Contains(BankAbility.LiveBalance), account.Receives)).ToList());
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getLinkedAccounts")
            .WithTags("Banks")
            .WithSummary("The bank accounts that the person has linked, the oldest first.");
}
