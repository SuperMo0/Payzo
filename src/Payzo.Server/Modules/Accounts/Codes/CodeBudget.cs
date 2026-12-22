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

    /// <summary>
    /// How often one number can use what is kept. A robot with a number of its own would otherwise use all of it up.
    /// </summary>
    private const int FromTheRestADay = 3;

    /// <summary>Keeps the price free, before the message is sent. The operator hears of the first refusal of the day.</summary>
    /// <param name="priceUsd">What it costs at most.</param>
    /// <param name="knownNumber">The lookup of the number, if this phone has proven it before.</param>
    public async Task<RateLimit> TakeAsync(decimal priceUsd, string? knownNumber)
    {
        var budget = options.Value.DailyBudgetUsd;
        var paid = await TakeUpToAsync(budget * ForEverybody, priceUsd);
        if (paid.IsAllowed)
        {
            return paid;
        }

        if (knownNumber is null)
        {
            log.SignUpPaused(await IsFirstTodayAsync("sign-up"), budget);
            return paid;
        }

        var share = await limits.TakeAsync($"code-budget-rest/{knownNumber}", FromTheRestADay, Day);
        if (!share.IsAllowed)
        {
            log.StillPaused();
            return share;
        }

        paid = await TakeUpToAsync(budget, priceUsd);
        if (!paid.IsAllowed)
        {
            await limits.GiveBackAsync(share);
            log.SignInPaused(await IsFirstTodayAsync("sign-in"), budget);
        }

        return paid;
    }

    private async Task<RateLimit> TakeUpToAsync(decimal mostUsd, decimal priceUsd)
    {
        var quota = new Quota("code-budget", Micros(mostUsd), Day, Micros(priceUsd));
        var seen = (await limits.LookAsync(quota))[0];
        return seen.IsAllowed ? await limits.TakeAsync(quota with { Most = long.MaxValue }) : seen;
    }

    private async Task<bool> IsFirstTodayAsync(string what) => (await limits.TakeAsync($"code-budget-told/{what}", 1, Day)).IsAllowed;

    /// <summary>When it is known what the message really cost.</summary>
    public Task SettleAsync(RateLimit paid, decimal costUsd) => limits.GiveBackAsync(paid.Counter, paid.Amount - Micros(costUsd));

    /// <summary>The provider gave the money back, so that day can spend it again.</summary>
    public Task RefundAsync(decimal costUsd, DateTimeOffset sentAt) =>
        limits.GiveBackAsync(RateLimits.CounterOf(new("code-budget", 0, Day), sentAt), Micros(costUsd));

    private static long Micros(decimal usd) => (long)decimal.Round(usd * 1_000_000);
}
