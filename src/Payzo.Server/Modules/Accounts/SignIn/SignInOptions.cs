using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Codes.Providers;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>Who may sign up, and how their codes are sent. Checked at start-up.</summary>
internal sealed class SignInOptions
{
    public const string Section = OwnWebsite.Section;

    /// <summary>Only mobile numbers of this country are accepted: a two-letter code (ISO 3166-1).</summary>
    [Required]
    public string Country { get; init; } = "SY";

    /// <summary>What sends the codes. There is no default: without a way to send codes, nobody could sign in.</summary>
    [Required]
    [EnumDataType(typeof(CodeSender))]
    public CodeSender? CodeSender { get; init; }

    /// <summary>
    /// Payzo's own address, such as <c>https://payzo.example</c>. The screen for the code and an SMS tell people to type it
    /// only there, and Telegram sends its reports there. On a developer's own computer it may be without HTTPS.
    /// </summary>
    public Uri? PublicAddress { get; init; }

    /// <summary>
    /// How many codes one phone number can get in an hour. This and the next three count strangers to the number
    /// together, and each phone that has proven the number for itself.
    /// </summary>
    [Range(1, 1000)]
    public int CodesPerHour { get; init; } = 5;

    /// <summary>The same for a day: at the turn of an hour, those of two hours could come close together.</summary>
    [Range(1, 1000)]
    public int CodesPerDay { get; init; } = 10;

    /// <summary>How many wrong codes can be typed for one phone number in an hour, over all the codes it got.</summary>
    [Range(1, 1000)]
    public int WrongCodesPerHour { get; init; } = 5;

    [Range(1, 1000)]
    public int WrongCodesPerDay { get; init; } = 10;

    /// <summary>How many codes one phone can ask for in an hour, for all numbers together.</summary>
    [Range(1, 1000)]
    public int CodesPerDeviceAnHour { get; init; } = 10;

    [Range(1, 1000)]
    public int CodesPerDeviceADay { get; init; } = 20;

    /// <summary>
    /// How many codes one internet address can ask for in an hour, for all phones that haven't proven the number before.
    /// In Syria a mobile network may put a whole city behind one address, so this only slows a flood down. It
    /// doesn't protect the usual <see cref="DailyBudgetUsd"/>: one address can use that up within minutes. Somebody can hold
    /// it full, which keeps new phones behind the same address out (docs/adr/0009-codes-and-abuse.md).
    /// </summary>
    [Range(1, 100_000)]
    public int CodesPerNetworkAnHour { get; init; } = 120;

    /// <summary>
    /// What codes may cost in a day, in US dollars. After that, sign-up pauses until the next day. A code in Telegram costs
    /// one cent, so this is 20 of them, and the last four are for phones that have signed in before. It is enough for trying
    /// Payzo out, and strangers can use it up in minutes. Raise it before inviting many people: <c>PAYZO_CODES_USD_A_DAY</c>
    /// in <c>.env</c>, and a restart.
    /// </summary>
    [Range(typeof(decimal), "0.01", "10000")]
    public decimal DailyBudgetUsd { get; init; } = 0.20m;

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<SignInOptions>
    {
        public ValidateOptionsResult Validate(string? name, SignInOptions options) =>
            !Phones.IsCountry(options.Country)
                ? ValidateOptionsResult.Fail($"{Section}:Country is not a country's two-letter code")
                : options.CodeSender == SignIn.CodeSender.DeveloperInbox && !environment.IsDevelopment()
                    ? ValidateOptionsResult.Fail($"{Section}:CodeSender can't be the developer inbox outside a developer's own computer: anybody could read the codes there")
                : options.CodeSender == SignIn.CodeSender.Screen && !environment.IsDevelopment() && !environment.IsStaging()
                    ? ValidateOptionsResult.Fail($"{Section}:CodeSender can't be the screen outside a demo (ASPNETCORE_ENVIRONMENT=Staging): anybody could sign up with somebody else's number")
                : !OwnWebsite.IsGood(options.PublicAddress, environment)
                    ? ValidateOptionsResult.Fail(OwnWebsite.Wrong)
                    : ValidateOptionsResult.Success;
    }
}

internal enum CodeSender
{
    /// <summary>Keeps the codes where the developer can read them, instead of sending them.</summary>
    DeveloperInbox,

    /// <summary>Sends them to the person's Telegram, and by SMS where that is switched on (<see cref="SmsOptions"/>).</summary>
    Telegram,

    /// <summary>
    /// Shows them on the page where they are typed (<see cref="ScreenCodes"/>). Only for a demo, whose visitors make a number up: the code
    /// proves nothing there, and whoever types a number that has an account needs only its PIN.
    /// </summary>
    Screen,
}
