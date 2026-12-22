using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes.Providers;

/// <summary>Codes by SMS, for numbers that Telegram can't reach and for when Telegram is down.</summary>
internal sealed class SmsOptions
{
    public const string Section = "SignIn:Sms";

    /// <summary>
    /// Off. Before anybody switches this on, all of this has to be true:
    /// <list type="bullet">
    /// <item>Telegram is still offered, because codes over the phone network are the weaker way (NIST SP 800-63B-4 calls
    /// them "restricted"). The server refuses to start with SMS alone.</item>
    /// <item>The team has checked whether the Syrian operators can report that a number moved to another SIM a short while
    /// ago. A thief who got somebody's number moved also gets their codes. If they can, build that check first.</item>
    /// <item>Infobip has given a quote for Syria, and <see cref="PriceUsd"/> says that price: the daily budget counts with it. Four fifths of
    /// <see cref="SignInOptions.DailyBudgetUsd"/> have to be enough for one SMS, or the server doesn't start.</item>
    /// <item>A <see cref="Sender"/> name is registered for Syriatel and for MTN.</item>
    /// <item>Codes have really arrived at +963 numbers of both operators.</item>
    /// <item>A slow Telegram and an SMS after it fit into the 10 seconds that the app waits. With the times in
    /// <see cref="CodeProviders"/> they can take a little longer, and then the person hears that Payzo can't be reached,
    /// although the SMS comes.</item>
    /// </list>
    /// </summary>
    public bool IsOn { get; init; }

    /// <summary>The address of our own at Infobip, such as <c>https://xxxxx.api.infobip.com/</c>.</summary>
    public Uri? Address { get; init; }

    public string ApiKey { get; init; } = "";

    /// <summary>The registered name that people see as the sender.</summary>
    [StringLength(11)]
    public string Sender { get; init; } = "Payzo";

    /// <summary>
    /// What one SMS costs at most, in US dollars. Nobody has given us a price for Syria yet: others ask 0.21 to 0.33.
    /// </summary>
    [Range(typeof(decimal), "0.001", "5")]
    public decimal PriceUsd { get; init; } = 0.35m;

    internal sealed class Validator(IOptions<SignInOptions> signIn) : IValidateOptions<SmsOptions>
    {
        public ValidateOptionsResult Validate(string? name, SmsOptions options) =>
            !options.IsOn ? ValidateOptionsResult.Skip
            : signIn.Value.CodeSender != CodeSender.Telegram ? ValidateOptionsResult.Fail($"{Section}:IsOn needs Telegram too: SMS can't be the only way")
            : options.ApiKey.Length == 0 ? ValidateOptionsResult.Fail($"{Section}:ApiKey is missing")
            : !CodeProviders.IsPrivate(options.Address) ? ValidateOptionsResult.Fail($"{Section}:Address is missing or doesn't start with https")
            : options.PriceUsd > CodeBudget.ForSignUp(signIn.Value) ? ValidateOptionsResult.Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"{Section}:PriceUsd is {options.PriceUsd:0.00##}, and of {SignInOptions.Section}:DailyBudgetUsd only {CodeBudget.ForSignUp(signIn.Value):0.00##} is for sign-up: nobody new could ever get an SMS"))
            : ValidateOptionsResult.Success;
    }
}

/// <summary>Sends codes with <see href="https://www.infobip.com/docs/api/channels/sms">Infobip's SMS API</see>.</summary>
internal sealed class InfobipSms(
    HttpClient http, IOptions<SmsOptions> options, IOptions<SignInOptions> signIn, CodeLog log) : ICodeSender
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    public CodeChannel Channel => CodeChannel.Sms;

    public decimal PriceUsd => options.Value.PriceUsd;

    public async Task<Delivery> SendAsync(CodeMessage message)
    {
        try
        {
            var answer = await http.AskAsync<Answer>(
                "sms/3/messages",
                new
                {
                    Messages = new[]
                    {
                        new
                        {
                            options.Value.Sender,
                            Destinations = new[] { new { To = message.Phone.International[1..], MessageId = message.Id.ToString("N") } },
                            Content = new { Text = TextOf(message.Code, signIn.Value.PublicAddress!.Host) },
                            Options = new { ValidityPeriod = new { Amount = (int)SignInAttempts.CodeLifetime.TotalMinutes, TimeUnit = "MINUTES" } },
                        },
                    },
                },
                Json);
            var status = answer?.Messages is [{ Status: { } only }, ..] ? only : null;
            if (status?.GroupName is "PENDING" or "DELIVERED")
            {
                return new(CodeResult.Sent, PriceUsd, answer!.Messages![0].MessageId);
            }

            // Only a clear no is free: a refused message, or a request that is our mistake (E400 and so on).
            var isRefused = status?.GroupName is "REJECTED" or "UNDELIVERABLE" || answer?.ErrorCode?.StartsWith("E4", StringComparison.Ordinal) == true;
            log.ProviderFailed(Channel, status?.Name ?? answer?.ErrorCode ?? "an answer that makes no sense");
            return new(CodeResult.Failed, isRefused ? 0 : PriceUsd);
        }
        catch (NoAnswerException none)
        {
            log.ProviderFailed(Channel, none.Reason);
            return new(CodeResult.Failed, none.WasAsked ? PriceUsd : 0);
        }
    }

    /// <summary>
    /// Warns against passing the code on. The last line follows a <see href="https://wicg.github.io/sms-one-time-codes/">
    /// standard</see>: iPhones and Android then offer to fill the code in, and only on this address. In Arabic, one SMS has
    /// room for 70 characters, and a second one costs as much again.
    /// </summary>
    private static string TextOf(string code, string host) => RequestLanguage.Current == RequestLanguage.English
        ? $"Payzo code: {code}\nNever give it to anyone, not even us. Type it only at:\n@{host} #{code}"
        : $"رمز بايزو: {code}\nلا تعطه لأحد. اكتبه فقط في:\n@{host} #{code}";

    private sealed record Answer(Message[]? Messages, string? ErrorCode);

    private sealed record Message(string? MessageId, Status? Status);

    private sealed record Status(string? GroupName, string? Name);
}
