using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.Passkeys;

/// <summary>Checked at start-up.</summary>
internal sealed partial class PasskeySettings
{
    public const string Section = "Passkeys";

    /// <summary>Every browser on a developer's own computer allows passkeys for this name, on any port and without HTTPS.</summary>
    private const string OwnComputer = "localhost";

    /// <summary>
    /// The address of the app without <c>https://</c>, such as <c>payzo.example</c>. Never change it once the first customer
    /// has turned Face ID on: a passkey belongs to its domain for good, so all of them would stop working at once.
    /// </summary>
    public string Domain { get; init; } = "";

    /// <summary>
    /// Whether this page may ask for a passkey: only our own, over HTTPS, and not inside another page. By default, Identity
    /// compares it with the request's <c>Origin</c> header, which a false page between the person and us could set.
    /// </summary>
    public bool IsOurs(PasskeyOriginValidationContext page) => !page.CrossOrigin && IsOurs(page.Origin);

    /// <summary>The same, where somebody else looks whether it is inside another page.</summary>
    /// <param name="page">Such as <c>https://payzo.example</c>.</param>
    public bool IsOurs(string page) => Domain == OwnComputer
        ? Uri.TryCreate(page, UriKind.Absolute, out var address) && address.Host == OwnComputer
        : page == $"https://{Domain}";

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<PasskeySettings>
    {
        public ValidateOptionsResult Validate(string? name, PasskeySettings options)
        {
            var wrong = options.Domain.Length == 0 ? "is missing"
                : options.Domain == OwnComputer ? environment.IsDevelopment() ? null : "can't be localhost outside a developer's own computer"
                : DomainName.IsMatch(options.Domain) ? null
                : "is not a domain, such as payzo.example";
            return wrong is null ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail($"{Section}:{nameof(Domain)} {wrong}");
        }
    }

    // Letters, digits and hyphens between dots, and at the end no number, or it would be an address such as 10.0.0.1.
    [GeneratedRegex(@"^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]([a-z0-9-]*[a-z0-9])\z")]
    private static partial Regex DomainName { get; }
}

internal static class PasskeyExtensions
{
    /// <summary>Identity's passkeys, for unlocking and approving. docs/adr/0003-signing-in.md has the reasons.</summary>
    public static void AddPasskeys(this IServiceCollection services)
    {
        services.AddOptions<PasskeySettings>().BindConfiguration(PasskeySettings.Section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<PasskeySettings>, PasskeySettings.Validator>();
        services.AddOptions<IdentityPasskeyOptions>().Configure<IOptions<PasskeySettings>>((identity, ours) =>
        {
            identity.ServerDomain = ours.Value.Domain;
            identity.ValidateOrigin = page => ValueTask.FromResult(ours.Value.IsOurs(page));
            // The phone looks at the face, the finger or its own code each time, and doesn't ask for a key on a USB stick.
            identity.UserVerificationRequirement = "required";
            identity.AuthenticatorAttachment = "platform";
        });
        services.AddScoped<IPasskeyHandler<Customer>, PasskeyHandler<Customer>>();
        services.AddScoped<PasskeyCeremonies>();
        services.AddScoped<PaymentSignatures>();
    }
}
