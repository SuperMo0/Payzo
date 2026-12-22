using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Codes.Providers;

/// <summary>Our account at Telegram Gateway. Needed only if <c>SignIn:CodeSender</c> is <c>Telegram</c>.</summary>
internal sealed class TelegramOptions
{
    public const string Section = "SignIn:Telegram";

    /// <summary>The access token from the account's settings. It also checks the signatures of Telegram's reports.</summary>
    public string Token { get; init; } = "";

    /// <summary>Where Telegram Gateway is.</summary>
    [Required]
    public Uri Address { get; init; } = new("https://gatewayapi.telegram.org/");

    /// <summary>A verified channel of the same account that signs the messages. Without one, Telegram names none.</summary>
    public string? SenderUsername { get; init; }

    /// <summary>What Telegram charges for one message, in US dollars.</summary>
    [Range(typeof(decimal), "0", "1")]
    public decimal PriceUsd { get; init; } = 0.01m;

    internal sealed class Validator(IOptions<SignInOptions> signIn) : IValidateOptions<TelegramOptions>
    {
        public ValidateOptionsResult Validate(string? name, TelegramOptions options) =>
            signIn.Value.CodeSender != CodeSender.Telegram ? ValidateOptionsResult.Skip
            : options.Token.Length == 0 ? ValidateOptionsResult.Fail($"{Section}:Token is missing")
            : !CodeProviders.IsPrivate(options.Address) ? ValidateOptionsResult.Fail($"{Section}:Address has to start with https")
            : ValidateOptionsResult.Success;
    }
}

/// <summary>What Telegram says about one message, in an answer and in a report.</summary>
internal sealed record TelegramStatus(
    string? RequestId, decimal RequestCost, bool IsRefunded, TelegramDelivery? DeliveryStatus, string? Payload);

internal sealed record TelegramDelivery(string? Status, long UpdatedAt);

/// <summary>
/// Sends codes with <see href="https://core.telegram.org/gateway/api">Telegram Gateway</see>. It first asks whether the
/// number can get messages, which costs as much as sending; the message itself is then free. Telegram writes the
/// message: we can only give it the code.
/// </summary>
internal sealed class TelegramGateway(
    HttpClient http, IOptions<TelegramOptions> options, IOptions<SignInOptions> signIn, CodeLog log) : ICodeSender
{
    /// <summary>A code that comes later than it lasts is of no use, and then Telegram gives the money back.</summary>
    private static readonly int LifetimeInSeconds = (int)SignInAttempts.CodeLifetime.TotalSeconds;

    public CodeChannel Channel => CodeChannel.Telegram;

    public decimal PriceUsd => options.Value.PriceUsd;

    public async Task<Delivery> SendAsync(CodeMessage message)
    {
        decimal? paid = null;
        try
        {
            var asked = await http.AskAsync<Answer>(
                "checkSendAbility", new { PhoneNumber = message.Phone.International }, CodeProviders.SnakeCase);
            if (asked is not { Ok: true, Result.RequestId: { } requestId })
            {
                // Telegram has no list of its errors. Those about the number itself start like this. An error costs nothing. If
                // somebody in between answered with a page of their own, nobody knows whether we paid.
                return asked is not { Ok: false, Error: { } refusal } ? Failed(reason: null, PriceUsd)
                    : refusal.StartsWith("PHONE_NUMBER_", StringComparison.Ordinal) ? new(CodeResult.Unreachable, CostUsd: 0)
                    : Failed(refusal, cost: 0);
            }

            var cost = asked.Result.RequestCost;
            paid = cost;
            // One request id is good for one message, so sending again after a lost answer sends nothing twice.
            var sent = await http.AskAsync<Answer>(
                "sendVerificationMessage",
                new
                {
                    PhoneNumber = message.Phone.International,
                    RequestId = requestId,
                    message.Code,
                    options.Value.SenderUsername,
                    Ttl = LifetimeInSeconds,
                    Payload = message.Id.ToString("N"),
                    CallbackUrl = new Uri(signIn.Value.PublicAddress!, TelegramReports.Path).AbsoluteUri,
                },
                CodeProviders.SnakeCase,
                isSafeToRepeat: true);
            return sent is { Ok: true } or { Error: "MESSAGE_ALREADY_SENT" }
                ? new(CodeResult.Sent, cost, requestId)
                : Failed(sent?.Error, cost, requestId);
        }
        catch (Exception error) when (error.IsNoAnswer())
        {
            // The first question is what costs money. If its answer got lost, we may have paid.
            return Failed(error.GetType().Name, paid ?? (error.WasNeverAsked() ? 0 : PriceUsd));
        }
    }

    private Delivery Failed(string? reason, decimal cost, string? requestId = null)
    {
        log.ProviderFailed(Channel, reason ?? "an answer that makes no sense");
        return new(CodeResult.Failed, cost, requestId);
    }

    private sealed record Answer(bool Ok, TelegramStatus? Result, string? Error);
}
