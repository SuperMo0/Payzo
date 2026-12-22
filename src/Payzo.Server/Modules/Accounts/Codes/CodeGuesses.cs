using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// Counts wrong codes over all the codes that a group got, so another code gives nobody more tries. All strangers to a
/// number are one group. A phone that has proven the number is a group of its own, so strangers can't use up its tries.
/// </summary>
internal sealed class CodeGuesses(RateLimits limits, IOptions<SignInOptions> options)
{
    /// <summary>What this group has left. Without any tries, another code would be of no use.</summary>
    public Task<RateLimit[]> LookAsync(string group) => limits.LookAsync(Of(group));

    /// <summary>Counts one guess before anybody looks at it.</summary>
    /// <returns>What counted it, or only the limit that has no room.</returns>
    public Task<RateLimit[]> TakeAsync(string group) => limits.TakeAllAsync(Of(group));

    /// <summary>For a right one.</summary>
    public Task GiveBackAsync(IEnumerable<RateLimit> guess) => limits.GiveBackAsync(guess);

    private Quota[] Of(string group) =>
    [
        new($"wrong-codes/{group}", options.Value.WrongCodesPerDay * 9, TimeSpan.FromDays(1)),
        new($"wrong-codes/{group}", options.Value.WrongCodesPerHour * 9, TimeSpan.FromHours(1)),
    ];
}
