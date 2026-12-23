using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="Bank">The bank's name, in the language that was asked for.</param>
/// <param name="Ending">The last four digits of the account number. The app never gets the rest.</param>
/// <param name="Name">The person's full name, as this bank has it. Whoever sends money to this account sees it.</param>
/// <param name="ShowsBalance">Whether the bank can say what is in it. If not, the app doesn't ask.</param>
/// <param name="Receives">
/// Whether money for the person arrives here. That is so for one of their accounts, or for none if Payzo can't send money to that one any
/// more. Then the person has to choose or link another, or nobody can send them money.
/// </param>
/// <param name="CanReceive">Whether the person can choose this one for that. If not, Payzo sends no money to this bank now.</param>
/// <param name="IsChosen">
/// Whether it is the one that they have chosen, also if no money can arrive there now. Whoever removes it says where money arrives
/// instead, if another one can get it.
/// </param>
internal sealed record LinkedAccountResponse(Guid Id, string Bank, string Ending, string Name, bool ShowsBalance, bool Receives, bool CanReceive, bool IsChosen);

internal static class GetLinkedAccounts
{
    public static void MapGetLinkedAccounts(this IEndpointRouteBuilder api) =>
        api.MapGet("/linked-accounts", async (LinkedAccounts accounts, CancellationToken cancellationToken) =>
            {
                var all = await accounts.AllAsync(cancellationToken);
                return TypedResults.Ok(all.Select(account => new LinkedAccountResponse(
                    account.Id, account.Bank.Name, account.Number[^Math.Min(4, account.Number.Length)..], account.Name,
                    account.Bank.Abilities.Contains(BankAbility.LiveBalance), account.Receives, account.CanReceive, account.IsChosen)).ToList());
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getLinkedAccounts")
            .WithTags("Banks")
            .WithSummary("The bank accounts that the person has linked, the oldest first.");
}
