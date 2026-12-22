using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Codes.Providers;
using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>Who may sign up, and how their codes are sent. Checked at start-up.</summary>
internal sealed class SignInOptions
{
    public const string Section = "SignIn";

    /// <summary>Only mobile numbers of this country are accepted: a two-letter code (ISO 3166-1).</summary>
    [Required]
    public string Country { get; init; } = "SY";

    /// <summary>What sends the codes. There is no default: without a way to send codes, nobody could sign in.</summary>
    [Required]
    [EnumDataType(typeof(CodeSender))]
    public CodeSender? CodeSender { get; init; }

    /// <summary>
    /// Payzo's own address, such as <c>https://payzo.example</c>. An SMS tells people to type the code only there, and
    /// Telegram sends its reports there. Needed with every real way to send codes.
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

    /// <summary>
    /// How many codes one phone number can get in a day, whoever asks. More than strangers can use up, so only somebody
    /// who holds the phone gets this far.
    /// </summary>
    [Range(1, 10_000)]
    public int CodesPerDayInAll { get; init; } = 30;

    /// <summary>How many codes one phone can ask for in an hour, for all numbers together.</summary>
    [Range(1, 1000)]
    public int CodesPerDeviceAnHour { get; init; } = 10;

    [Range(1, 1000)]
    public int CodesPerDeviceADay { get; init; } = 20;

    /// <summary>
    /// How many codes one internet address can ask for in an hour, for all phones that haven't proven the number before.
    /// In Syria a mobile network may put a whole city behind one address, so this only slows a flood down: with the
    /// default budget, one address needs more than three hours to use up a day's money, and never shuts anybody out
    /// for longer than an hour.
    /// </summary>
    [Range(1, 100_000)]
    public int CodesPerNetworkAnHour { get; init; } = 120;

    /// <summary>What codes may cost in a day, in US dollars. After that, sign-up pauses until the next day.</summary>
    [Range(typeof(decimal), "0.01", "10000")]
    public decimal DailyBudgetUsd { get; init; } = 5;

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<SignInOptions>
    {
        public ValidateOptionsResult Validate(string? name, SignInOptions options) =>
            !Phones.IsCountry(options.Country)
                ? ValidateOptionsResult.Fail($"{Section}:Country is not a country's two-letter code")
                : options.CodeSender == SignIn.CodeSender.DeveloperInbox && !environment.IsDevelopment()
                    ? ValidateOptionsResult.Fail($"{Section}:CodeSender can't be the developer inbox outside a developer's own computer: anybody could read the codes there")
                : options.CodeSender == SignIn.CodeSender.Telegram && !IsWebsite(options.PublicAddress)
                    ? ValidateOptionsResult.Fail($"{Section}:PublicAddress has to be Payzo's own address, such as https://payzo.example")
                    : ValidateOptionsResult.Success;

        private static bool IsWebsite(Uri? address) =>
            address is not null && address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.PathAndQuery == "/";
    }
}

internal enum CodeSender
{
    /// <summary>Keeps the codes where the developer can read them, instead of sending them.</summary>
    DeveloperInbox,

    /// <summary>Sends them to the person's Telegram, and by SMS where that is switched on (<see cref="SmsOptions"/>).</summary>
    Telegram,
}
