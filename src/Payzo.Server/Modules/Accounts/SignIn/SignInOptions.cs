using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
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

    /// <summary>How many codes one phone number can get in an hour.</summary>
    [Range(1, 20)]
    public int CodesPerHour { get; init; } = 5;

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<SignInOptions>
    {
        public ValidateOptionsResult Validate(string? name, SignInOptions options) =>
            !Phones.IsCountry(options.Country)
                ? ValidateOptionsResult.Fail($"{Section}:Country is not a country's two-letter code")
                : options.CodeSender == SignIn.CodeSender.DeveloperInbox && !environment.IsDevelopment()
                    ? ValidateOptionsResult.Fail($"{Section}:CodeSender can't be the developer inbox outside a developer's own computer: anybody could read the codes there")
                    : ValidateOptionsResult.Success;
    }
}

internal enum CodeSender
{
    /// <summary>Keeps the codes where the developer can read them, instead of sending them.</summary>
    DeveloperInbox,
}
