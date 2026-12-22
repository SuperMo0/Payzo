using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes.Providers;

/// <summary>
/// Telegram tells us here whether a message arrived, and whether it gives the money back. Anybody can send something to
/// this address, so a report counts only with Telegram's signature and a recent time.
/// </summary>
internal static class TelegramReports
{
    public const string Path = "/api/v1/telegram/reports";

    /// <summary>How far the time in a report may be from ours. An old one that somebody recorded doesn't count.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(5);

    public static void MapTelegramReports(this IEndpointRouteBuilder api) =>
        api.MapPost("/telegram/reports", async (
                HttpRequest request, IOptions<TelegramOptions> options, SentMessages messages, TimeProvider time, CodeLog log,
                CancellationToken cancellationToken) =>
            {
                // The signature is for exactly these bytes, so nothing may read them as JSON first.
                using var body = new MemoryStream();
                await request.Body.CopyToAsync(body, cancellationToken);
                var report = body.ToArray();
                if (!IsFromTelegram(
                    report, request.Headers["X-Request-Timestamp"].ToString(), request.Headers["X-Request-Signature"].ToString(),
                    options.Value.Token, time.GetUtcNow()))
                {
                    log.FalseReport();
                    return Problems.Problem("not-from-telegram", "This has no good signature of Telegram or is too old.", StatusCodes.Status403Forbidden);
                }

                // Telegram repeats a report until it gets a 200, so one that we can't use gets that too.
                if (Read(report) is not { } status || !Guid.TryParse(status.Payload, out var id)
                    || !await messages.ReportAsync(id, ResultOf(status), status.IsRefunded, TimeOf(status)))
                {
                    log.StrangeReport();
                }

                return Results.Ok();
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

    /// <summary>As <see href="https://core.telegram.org/gateway/api#checking-report-integrity">Telegram's documentation</see> says.</summary>
    private static bool IsFromTelegram(byte[] report, string timestamp, string signature, string token, DateTimeOffset now)
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        byte[] signed = [.. Encoding.UTF8.GetBytes(timestamp), (byte)'\n', .. report];
        var expected = HMACSHA256.HashData(key, signed);
        var given = new byte[HMACSHA256.HashSizeInBytes];
        return Convert.FromHexString(signature, given, out _, out var length) == System.Buffers.OperationStatus.Done
            && length == given.Length
            && CryptographicOperations.FixedTimeEquals(expected, given)
            && long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && Math.Abs(now.ToUnixTimeSeconds() - seconds) <= 99 * Recent.TotalSeconds;
    }

    private static TelegramStatus? Read(byte[] report)
    {
        try
        {
            return JsonSerializer.Deserialize<TelegramStatus>(report, CodeProviders.SnakeCase);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static CodeResult? ResultOf(TelegramStatus status) => status.DeliveryStatus?.Status switch
    {
        "sent" => CodeResult.Sent,
        "delivered" => CodeResult.Delivered,
        "read" => CodeResult.Read,
        "expired" => CodeResult.Expired,
        "revoked" => CodeResult.Revoked,
        _ => null,
    };

    private static DateTimeOffset TimeOf(TelegramStatus status) =>
        DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(status.DeliveryStatus?.UpdatedAt ?? 0, 0, int.MaxValue));
}
