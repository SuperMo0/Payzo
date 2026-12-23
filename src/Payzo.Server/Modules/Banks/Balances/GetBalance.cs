using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Linking;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Banks.Balances;

/// <param name="Amount">What can be spent now, in hundredths of a lira. Below zero if the account is overdrawn.</param>
internal sealed record BalanceResponse(long Amount, string Currency);

/// <summary>
/// Asks the bank what is in an account, at this moment. The answer goes to the person and nowhere else: it isn't stored,
/// cached or logged.
/// </summary>
internal static class GetBalance
{
    public static void MapGetBalance(this IEndpointRouteBuilder api) =>
        api.MapGet("/linked-accounts/{id:guid}/balance", async (
                Guid id, HttpContext context, CurrentCustomer customer, LinkedAccounts accounts, BankConnections banks, RateLimits limits,
                IOptions<BanksSettings> settings, ILogger<LinkedAccounts> logger, CancellationToken cancellationToken) =>
            {
                var account = (await accounts.AllAsync(cancellationToken)).SingleOrDefault(one => one.Id == id);
                if (account is null)
                {
                    return BalanceProblems.UnknownAccount;
                }

                if (!account.Bank.Abilities.Contains(BankAbility.LiveBalance))
                {
                    return BalanceProblems.NotShown;
                }

                var limit = await limits.TakeAsync($"balances:{customer.Id}", settings.Value.MostBalancesAnHour, TimeSpan.FromHours(1));
                if (!limit.IsAllowed)
                {
                    return BalanceProblems.TooMany(context, limit.EndsIn);
                }

                using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                patience.CancelAfter(settings.Value.Patience);
                try
                {
                    var connection = banks.Find(account.Bank.Id)!.Value.Connection;
                    return Results.Ok(new BalanceResponse(await connection.ReadBalanceAsync(account.Access, new(account.Bank.Id, account.Number), patience.Token), Lira.Currency));
                }
                catch (BankConnectionException error)
                {
                    logger.BalanceFailed(account.Bank.Id, error.Problem, error.Message);
                    return error.Problem switch
                    {
                        BankProblem.LinkEnded => BalanceProblems.LinkEnded,
                        BankProblem.NoAnswer => LinkProblems.BankSilent,
                        _ => BalanceProblems.Unclear,
                    };
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.BalanceFailed(account.Bank.Id, BankProblem.NoAnswer, "It took too long.");
                    return LinkProblems.BankSilent;
                }
            })
            .Produces<BalanceResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("getBalance")
            .WithTags("Banks")
            .WithSummary("Asks the bank what can be spent now from a linked account.");
}
