using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Operations;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>The phone or computer that asks for a code.</summary>
/// <param name="Id">Random. Whoever deletes their cookies is a new one.</param>
/// <param name="Marks">One for each number that was proven here, readable by nobody.</param>
internal sealed record Device(string Id, IReadOnlyList<string> Marks);

/// <summary>
/// Recognises a phone on which a number was proven before, with a cookie that stays after signing out. What strangers do
/// with that number then doesn't count for this phone
/// (<see href="https://owasp.org/www-community/Slow_Down_Online_Guessing_Attacks_with_Device_Cookies">device cookies</see>).
/// It opens nothing: this phone needs a code and the PIN like every other.
/// </summary>
internal sealed partial class Devices(KeyedHash hash)
{
    private static readonly CookieBuilder Cookie = HostCookies.Named("payzo-device");

    /// <summary>As long as browsers keep a cookie.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    /// <summary>A family can share a phone.</summary>
    private const int MostNumbers = 5;

    /// <summary>The device that sends this request. A new one gets its cookie with the answer.</summary>
    public static Device Of(HttpContext context)
    {
        if (Cookie.Read(context.Request) is { } value && Format.IsMatch(value))
        {
            return value.Split('.') is [var id, .. var marks] ? new(id, marks) : throw new InvalidOperationException();
        }

        var device = new Device(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)), []);
        Keep(context, device);
        return device;
    }

    /// <summary>Whether somebody proved here that the number is theirs.</summary>
    public bool Knows(Device device, PhoneNumber phone) => device.Marks.Contains(MarkOf(device, phone));

    public void Remember(HttpContext context, Device device, PhoneNumber phone)
    {
        var mark = MarkOf(device, phone);
        Keep(context, device with { Marks = [mark, .. device.Marks.Where(other => other != mark).Take(MostNumbers - 1)] });
    }

    /// <inheritdoc cref="ClientAddress.NetworkOf" />
    public string? NetworkOf(HttpContext context) => context.NetworkOf(hash);

    private static void Keep(HttpContext context, Device device) =>
        Cookie.Set(context, string.Join('.', [device.Id, .. device.Marks]), Lifetime);

    private string MarkOf(Device device, PhoneNumber phone) => hash.Of("known-device", $"{device.Id}/{phone.International}")[..32];

    [GeneratedRegex(@"^[A-Za-z0-9_-]{43}(\.[0-9A-F]{32}){0,5}\z")]
    private static partial Regex Format { get; }
}
