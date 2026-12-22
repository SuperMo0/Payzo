using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <param name="Money">What was kept free for a message, or the limit that had no room for it.</param>
/// <param name="Share">Which of the few codes this is that one number gets from what is kept for known phones.</param>
internal sealed record Payment(RateLimit Money, RateLimit? Share = null);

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

    /// <summary>What a day has for everybody. The rest is kept for phones that have proven their number before.</summary>
    public static decimal ForSignUp(SignInOptions options) => options.DailyBudgetUsd * ForEverybody;

    /// <summary>Keeps the price free, before the message is sent. The operator hears of the first refusal of the day.</summary>
    /// <param name="priceUsd">What it costs at most.</param>
    /// <param name="knownNumber">The lookup of the number, if this phone has proven it before.</param>
    public async Task<Payment> TakeAsync(decimal priceUsd, string? knownNumber)
    {
        var budget = options.Value.DailyBudgetUsd;
        var paid = await TakeUpToAsync(ForSignUp(options.Value), priceUsd);
        if (paid.IsAllowed)
        {
            return new(paid);
        }

        if (knownNumber is null)
        {
            log.SignUpPaused(await IsFirstTodayAsync("sign-up"), budget);
            return new(paid);
        }

        var share = await limits.TakeAsync($"code-budget-rest/{knownNumber}", FromTheRestADay, Day);
        if (!share.IsAllowed)
        {
            log.StillPaused();
            return new(share);
        }

        paid = await TakeUpToAsync(budget, priceUsd);
        if (!paid.IsAllowed)
        {
            await limits.GiveBackAsync(share);
            log.SignInPaused(await IsFirstTodayAsync("sign-in"), budget);
            return new(paid);
        }

        return new(paid, share);
    }

    private Task<RateLimit> TakeUpToAsync(decimal mostUsd, decimal priceUsd) =>
        limits.TakeAsync(new Quota("code-budget", Micros(mostUsd), Day, Micros(priceUsd)));

    private async Task<bool> IsFirstTodayAsync(string what) => (await limits.TakeAsync($"code-budget-told/{what}", 1, Day)).IsAllowed;

    /// <summary>When it is known what the message really cost. Only one that was sent uses up a share.</summary>
    public async Task SettleAsync(Payment payment, decimal costUsd, bool wasSent)
    {
        await limits.GiveBackAsync(payment.Money.Counter, payment.Money.Amount - Micros(costUsd));
        if (!wasSent && payment.Share is { } share)
        {
            await limits.GiveBackAsync(share);
        }
    }

    /// <summary>The provider gave the money back, so that day can spend it again.</summary>
    public Task RefundAsync(decimal costUsd, DateTimeOffset sentAt) =>
        limits.GiveBackAsync(RateLimits.CounterOf(new("code-budget", 0, Day), sentAt), Micros(costUsd));

    private static long Micros(decimal usd) => (long)decimal.Round(usd * 1_000_000);
}
