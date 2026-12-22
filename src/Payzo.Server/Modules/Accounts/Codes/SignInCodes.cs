using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <param name="Code">The code, unless the number had too many.</param>
/// <param name="Wait">How long until the number can get one again, if it had too many.</param>
internal readonly record struct SentCode(string? Code, TimeSpan Wait);

/// <summary>
/// Makes codes and sends them. How many counts per phone number, whether it has an account or not, so nobody can
/// flood a phone with messages or guess at one code after another.
/// </summary>
internal sealed class SignInCodes(
    RateLimits limits, Phones phones, ICodeSender sender, IOptions<SignInOptions> options, SignInLog log)
{
    /// <summary>Sends a new code. One that couldn't be sent doesn't count.</summary>
    public async Task<SentCode> SendAsync(PhoneNumber phone)
    {
        var limit = await limits.TakeAsync(
            $"codes/{Convert.ToHexString(phones.Lookup(phone))}", options.Value.CodesPerHour, TimeSpan.FromHours(1));
        if (!limit.IsAllowed)
        {
            log.TooManyCodes();
            return new(Code: null, limit.EndsIn);
        }

        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        try
        {
            await sender.SendAsync(phone, code);
        }
        catch
        {
            await limits.GiveBackAsync(limit);
            throw;
        }

        log.CodeSent();
        return new(code, Wait: default);
    }
}
