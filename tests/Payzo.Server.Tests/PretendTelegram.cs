using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Payzo.Server.Tests;

/// <summary>What Telegram does with a number.</summary>
public enum TelegramMood
{
    /// <summary>Sends the code.</summary>
    Fine,

    /// <summary>Says that the number has no Telegram.</summary>
    NoTelegram,

    /// <summary>Answers with an error of its own.</summary>
    Down,

    /// <summary>Takes too long to say whether the number has Telegram.</summary>
    Slow,

    /// <summary>Sends the message, but the first answer to that never arrives.</summary>
    LosesAnswer,

    /// <summary>Our prepaid money there is used up.</summary>
    NoMoney,

    /// <summary>Takes the question, and answers when the test calls <see cref="PretendTelegram.GoOn"/>.</summary>
    Waits,
}

/// <summary>A message that arrived in somebody's Telegram.</summary>
/// <param name="Code">The code in it.</param>
/// <param name="RequestId">What Telegram calls it.</param>
/// <param name="Payload">What we gave along.</param>
/// <param name="CallbackUrl">Where Telegram reports on it.</param>
/// <param name="Ttl">In how many seconds it has to arrive.</param>
public sealed record TelegramMessage(string Code, string RequestId, string Payload, string CallbackUrl, int Ttl);

/// <summary>
/// Stands in for Telegram Gateway, so that no test sends anything to anybody. It follows
/// <see href="https://core.telegram.org/gateway/api">its documentation</see>, and refuses what that doesn't allow.
/// </summary>
public sealed partial class PretendTelegram : IAsyncDisposable
{
    public const string Token = "AAEFAAAAQKI_a-token-for-the-tests";
    public const decimal Price = 0.01m;

    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, string> _requests = [];
    private readonly ConcurrentDictionary<string, TelegramMessage> _sent = [];
    private readonly ConcurrentDictionary<string, ConcurrentStack<TelegramMessage>> _phones = [];
    private readonly ConcurrentDictionary<string, TelegramMood> _moods = [];
    private readonly ConcurrentDictionary<string, int> _asked = [];

    private readonly ConcurrentDictionary<string, TaskCompletionSource> _waiting = [];

    private PretendTelegram(WebApplication app) => _app = app;

    /// <summary>All tests share one. Each has numbers of its own.</summary>
    public static PretendTelegram Shared { get; private set; } = null!;

    public string Address => _app.Urls.Single() + "/";

    public static async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var telegram = new PretendTelegram(app);
        app.MapPost("/checkSendAbility", (Delegate)telegram.CheckAsync);
        app.MapPost("/sendVerificationMessage", (Delegate)telegram.SendAsync);
        await app.StartAsync();
        Shared = telegram;
    }

    /// <summary>The messages in the Telegram of this number, the newest first.</summary>
    public TelegramMessage[] MessagesOf(string number) => _phones.TryGetValue(number, out var messages) ? [.. messages] : [];

    /// <summary>How often somebody asked whether this number has Telegram. Each time costs money, unless it hasn't.</summary>
    public int QuestionsAbout(string number) => _asked.GetValueOrDefault(number);

    public void Treat(string number, TelegramMood mood) => _moods[number] = mood;

    /// <summary>Lets it answer about a number for which it <see cref="TelegramMood.Waits"/>.</summary>
    public void GoOn(string number) => WaitingFor(number).SetResult();

    private TaskCompletionSource WaitingFor(string number) => _waiting.GetOrAdd(number, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>What Telegram writes into a report.</summary>
    public static string BodyOf(TelegramMessage message, string status, long at, bool isRefunded = false) => JsonSerializer.Serialize(new
    {
        request_id = message.RequestId,
        request_cost = Price,
        is_refunded = isRefunded,
        delivery_status = new { status, updated_at = at },
        payload = message.Payload,
    });

    /// <summary>A report as Telegram would sign and send it.</summary>
    public static HttpRequestMessage Report(string body, DateTimeOffset at, string token = Token)
    {
        var timestamp = at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var signature = HMACSHA256.HashData(SHA256.HashData(Encoding.UTF8.GetBytes(token)), Encoding.UTF8.GetBytes($"{timestamp}\n{body}"));
        return new(HttpMethod.Post, "/api/v1/telegram/reports")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
            Headers = { { "X-Request-Timestamp", timestamp }, { "X-Request-Signature", Convert.ToHexStringLower(signature) } },
        };
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task<IResult> CheckAsync(HttpContext context)
    {
        var asked = await ReadAsync(context);
        if (Refusal(context, asked) is { } refusal)
        {
            return refusal;
        }

        var phone = asked.GetProperty("phone_number").GetString()!;
        _asked.AddOrUpdate(phone, 1, (_, before) => before + 1);
        switch (_moods.GetValueOrDefault(phone))
        {
            case TelegramMood.NoTelegram:
                return Error("PHONE_NUMBER_NOT_FOUND");
            case TelegramMood.NoMoney:
                return Error("BALANCE_NOT_ENOUGH");
            case TelegramMood.Down:
                return Results.Text("<html>Bad Gateway</html>", statusCode: StatusCodes.Status502BadGateway);
            case TelegramMood.Waits:
                await WaitingFor(phone).Task.WaitAsync(context.RequestAborted);
                break;
            case TelegramMood.Slow:
                await Task.Delay(TimeSpan.FromMinutes(1), context.RequestAborted);
                break;
        }

        var id = RandomNumberGenerator.GetHexString(16, lowercase: true);
        _requests[id] = phone;
        return Ok(new { request_id = id, phone_number = phone, request_cost = Price, remaining_balance = 5.5 });
    }

    private async Task<IResult> SendAsync(HttpContext context)
    {
        var asked = await ReadAsync(context);
        if (Refusal(context, asked) is { } refusal)
        {
            return refusal;
        }

        var phone = asked.GetProperty("phone_number").GetString()!;
        var id = asked.GetProperty("request_id").GetString()!;
        var message = new TelegramMessage(
            asked.GetProperty("code").GetString()!, id, asked.GetProperty("payload").GetString()!,
            asked.GetProperty("callback_url").GetString()!, asked.GetProperty("ttl").GetInt32());
        if (!FourToEightDigits.IsMatch(message.Code) || message.Ttl is < 30 or > 3600
            || Encoding.UTF8.GetByteCount(message.Payload) > 128 || Encoding.UTF8.GetByteCount(message.CallbackUrl) > 256
            || !message.CallbackUrl.StartsWith("https://", StringComparison.Ordinal))
        {
            return Error("PARAMETER_INVALID");
        }

        if (_requests.GetValueOrDefault(id) != phone)
        {
            return Error("REQUEST_ID_INVALID");
        }

        if (!_sent.TryAdd(id, message))
        {
            return Error("MESSAGE_ALREADY_SENT");
        }

        _phones.GetOrAdd(phone, _ => new()).Push(message);
        if (_moods.GetValueOrDefault(phone) == TelegramMood.LosesAnswer)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), context.RequestAborted);
        }

        return Ok(new
        {
            request_id = id,
            phone_number = phone,
            request_cost = Price,
            delivery_status = new { status = "sent", updated_at = DateTimeOffset.UtcNow.ToUnixTimeSeconds() },
            payload = message.Payload,
        });
    }

    private static IResult? Refusal(HttpContext context, JsonElement asked) =>
        context.Request.Headers.Authorization != $"Bearer {Token}" ? Error("ACCESS_TOKEN_INVALID")
        : !E164.IsMatch(asked.GetProperty("phone_number").GetString()!) ? Error("PHONE_NUMBER_INVALID")
        : null;

    private static async Task<JsonElement> ReadAsync(HttpContext context) =>
        (await JsonDocument.ParseAsync(context.Request.Body)).RootElement;

    private static IResult Ok(object result) => Results.Json(new { ok = true, result });

    private static IResult Error(string error) => Results.Json(new { ok = false, error });

    [GeneratedRegex("^[0-9]{4,8}$")]
    private static partial Regex FourToEightDigits { get; }

    [GeneratedRegex(@"^\+[1-9][0-9]{6,14}$")]
    private static partial Regex E164 { get; }
}
