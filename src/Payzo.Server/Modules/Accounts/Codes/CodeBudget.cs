using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// What may be spent on codes in a day (<see cref="SignInOptions.DailyBudgetUsd"/>). It counts money and not messages,
/// because an SMS costs many times as much as a message in Telegram. A fifth is kept for phones that have proven the
/// number before, so bots that use up the rest can't keep our customers out.
/// </summary>
internal sealed class CodeBudget(RateLimits limits, IOptions<SignInOptions> options, CodeLog log)
{
    /// <summary>A day of the clock in UTC. It ends at three at night in Damascus.</summary>
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private const decimal ForEverybody = 0.8m;

    /// <summary>Keeps the price free, before the message is sent. The operator hears of the first refusal of the day.</summary>
    /// <param name="priceUsd">What it costs at most.</param>
    /// <param name="isKnownPhone">Whether this phone has proven the number before.</param>
    public async Task<RateLimit> TakeAsync(decimal priceUsd, bool isKnownPhone)
    {
        var budget = options.Value.DailyBudgetUsd * (isKnownPhone ? 1 : ForEverybody);
        var paid = await limits.TakeAsync(new Quota("code-budget", Micros(budget), Day, Micros(priceUsd)));
        if (!paid.IsAllowed)
        {
            var isFirst = (await limits.TakeAsync($"code-budget-told/{isKnownPhone}", 1, Day)).IsAllowed;
            log.BudgetUsedUp(isFirst, options.Value.DailyBudgetUsd, isKnownPhone);
        }

        return paid;
    }

    /// <summary>When it is known what the message really cost.</summary>
    public Task SettleAsync(RateLimit paid, decimal costUsd) => limits.GiveBackAsync(paid.Counter, paid.Amount - Micros(costUsd));

    /// <summary>The provider gave the money back, so that day can spend it again.</summary>
    public Task RefundAsync(decimal costUsd, DateTimeOffset sentAt) =>
        limits.GiveBackAsync(RateLimits.CounterOf(new("code-budget", 0, Day), sentAt), Micros(costUsd));

    private static long Micros(decimal usd) => (long)decimal.Round(usd * 1_000_000);
}
