using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="Id">Names the bank when starting a link.</param>
/// <param name="Name">In the language that was asked for.</param>
/// <param name="Abilities">What the bank can do. Offer only that.</param>
internal sealed record BankResponse(string Id, string Name, IReadOnlyList<BankAbility> Abilities);

internal static class GetBanks
{
    public static void MapGetBanks(this IEndpointRouteBuilder api) =>
        api.MapGet("/banks", (BankConnections banks) =>
                TypedResults.Ok(banks.Banks.Select(bank => new BankResponse(bank.Id, bank.Name, bank.Abilities)).ToList()))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getBanks")
            .WithTags("Banks")
            .WithSummary("The banks where an account can be linked.");
}
