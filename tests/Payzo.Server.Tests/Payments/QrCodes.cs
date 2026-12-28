using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests.Payments;

/// <summary>What people do with their QR codes, as the app does it for them.</summary>
internal static partial class QrCodes
{
    /// <summary>What a code of Payzo says, and nothing more. The id is the only part that differs.</summary>
    [GeneratedRegex("^000201010211266200327efcdaee36324305b71a3990ab0278200122([A-Za-z0-9_-]{22})5204000053037605802SY5905Payzo6002SY6304([0-9A-F]{4})$")]
    public static partial Regex Text { get; }

    /// <summary>The text of the person's own code.</summary>
    public static async Task<string> QrCodeAsync(this Browser browser)
    {
        var answer = await browser.PostAsync("/qr-code");
        Assert.Equal((HttpStatusCode.OK, null), (answer.Status, answer.Problem));
        return answer.Body.GetProperty("text").GetString()!;
    }

    /// <summary>Asks whose code this is.</summary>
    public static Task<Answer> ScanAsync(this Browser browser, string code) => browser.PostAsync("/recipients/scan", new { code });

    /// <summary>Prepares a payment to whoever has this code.</summary>
    public static Task<Answer> PrepareWithCodeAsync(this Person payer, string code, long amount) =>
        payer.Browser.PostWithKeyAsync("/payment-intents", new { fromAccountId = payer.Account, code, amount });

    /// <summary>A code with a good checksum over whatever somebody has written into it.</summary>
    /// <param name="code">Everything before the last four signs counts, and those are made anew.</param>
    public static string WithGoodChecksum(string code)
    {
        // Written here once more, and not taken from the server: what somebody forges doesn't come from there.
        var crc = 0xFFFF;
        foreach (var one in Encoding.UTF8.GetBytes(code[..^4]))
        {
            crc ^= one << 8;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = ((crc & 0x8000) == 0 ? crc << 1 : (crc << 1) ^ 0x1021) & 0xFFFF;
            }
        }

        return $"{code[..^4]}{crc:X4}";
    }
}
