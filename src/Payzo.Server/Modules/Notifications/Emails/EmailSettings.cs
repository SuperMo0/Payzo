using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// How many emails go out. All are counted by the days of the clock in UTC, which end at three at night in Damascus. Checked at start-up.
/// </summary>
internal sealed class EmailSettings : IValidatableObject
{
    public const string Section = "Email";

    /// <summary>
    /// How many all of Payzo sends in a day. The free plan of a provider often ends at 100. What is over that isn't sent, also not on the next
    /// day, and the log says so.
    /// </summary>
    [Range(1, 1_000_000)]
    public int MostADay { get; init; } = 100;

    /// <summary>How many of these, the last ones of the day, only codes can use. Without a code nobody can add an address, however many receipts go out.</summary>
    [Range(0, 1_000_000)]
    public int KeptForCodes { get; init; } = 20;

    /// <summary>How many receipts one person gets in a day, so that a busy shop doesn't take those of everybody else.</summary>
    [Range(1, 1_000_000)]
    public int MostReceiptsADay { get; init; } = 30;

    /// <summary>How many codes one person can ask for in a day, for all addresses together.</summary>
    [Range(1, 1000)]
    public int MostCodesADay { get; init; } = 5;

    /// <summary>How many codes go to one address in a day, whoever asks. Otherwise people could fill a stranger's mailbox together.</summary>
    [Range(1, 1000)]
    public int MostCodesADayToAddress { get; init; } = 3;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        KeptForCodes < MostADay ? [] : [new($"{Section}:{nameof(KeptForCodes)} has to be less than {Section}:{nameof(MostADay)}, or there are no receipts", [nameof(KeptForCodes)])];
}

/// <summary>Who sends our emails. Only the worker has this, so no server knows the password. Checked at start-up.</summary>
internal sealed class EmailServer
{
    public const string Section = $"{EmailSettings.Section}:Server";

    /// <summary>
    /// The provider: <c>smtps://smtp.example.com:465</c> encrypts from the start (RFC 8314), and <c>smtp://smtp.example.com:587</c> after
    /// STARTTLS. There is no way without.
    /// </summary>
    public Uri? Address { get; init; }

    public string User { get; init; } = "";

    public string Password { get; init; } = "";

    /// <summary>The address that our emails come from. The provider has to know that its domain is ours (SPF, DKIM and DMARC).</summary>
    public string From { get; init; } = "";

    /// <summary>
    /// The inbox of a developer's own computer, which knows no passwords and no encryption. The worker doesn't start with it anywhere else.
    /// </summary>
    public bool IsDeveloperInbox { get; init; }

    public bool EncryptsFromTheStart => Address!.Scheme == "smtps";

    public int Port => Address!.Port > 0 ? Address.Port : EncryptsFromTheStart ? 465 : 587;

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<EmailServer>
    {
        public ValidateOptionsResult Validate(string? name, EmailServer options)
        {
            string[] failures =
            [
                .. Unless(
                    options.Address is { IsAbsoluteUri: true, Scheme: "smtps" or "smtp", UserInfo: "", Host.Length: > 0, PathAndQuery: "" or "/" },
                    $"{nameof(Address)} has to be like smtps://smtp.example.com:465, or smtp://smtp.example.com:587 with STARTTLS"),
                .. Unless(options.From.Length > 0 && EmailAddress.Read(options.From) == options.From, $"{nameof(From)} has to be an email address and nothing else"),
                .. Unless(!options.IsDeveloperInbox || environment.IsDevelopment(), $"{nameof(IsDeveloperInbox)} can't be true outside a developer's own computer: emails would travel without encryption"),
                .. Unless(options.IsDeveloperInbox || options.User.Length > 0, $"{nameof(User)} is missing"),
                .. Unless(options.IsDeveloperInbox || options.Password.Length >= 0, $"{nameof(Password)} is missing"),
            ];
            return failures is [] ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);

            static string[] Unless(bool isGood, string wrong) => isGood ? [] : [$"{Section}:{wrong}"];
        }
    }
}
