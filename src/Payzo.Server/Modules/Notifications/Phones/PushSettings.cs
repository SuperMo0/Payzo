using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Modules.Notifications.Phones;

/// <summary>How notifications get to phones. Checked at start-up.</summary>
internal sealed class PushSettings : IValidatableObject
{
    public const string Section = "Push";

    /// <summary>
    /// Whom Google, Apple and the others can ask when something is wrong with our notifications: <c>mailto:</c> and an email address, or a
    /// page with <c>https:</c>. Apple refuses everything without a good one.
    /// </summary>
    [Required]
    public string Contact { get; init; } = "";

    /// <summary>
    /// The only names on the internet that Payzo sends notifications to, each with everything below it. If it is empty, these are
    /// those of <see cref="KnownServices"/>. A browser tells Payzo where its notifications go, and so could somebody who wants our
    /// server to call another one: inside our network, for example. When a browser that people use isn't in here, the log says so.
    /// </summary>
    public string[] Services { get; init; } = [];

    /// <summary>What sends them. On a developer's own computer they go to the inbox there instead.</summary>
    [EnumDataType(typeof(PushSender))]
    public PushSender Sender { get; init; }

    /// <summary>Where that inbox takes emails, such as <c>smtp://inbox:1025</c>.</summary>
    public Uri? Inbox { get; init; }

    /// <summary>How long a notification waits for a phone that is off. After a day it is no news any more.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "28.00:00:00")]
    public TimeSpan WaitsFor { get; init; } = TimeSpan.FromDays(1);

    /// <summary>Those of Chrome and most others on Android, of Firefox, of Safari, and of Edge on Windows.</summary>
    private static readonly string[] KnownServices = ["fcm.googleapis.com", "push.services.mozilla.com", "push.apple.com", "notify.windows.com"];

    /// <summary>Whether Payzo may send something to this address.</summary>
    public bool IsKnown(Uri address) =>
        address is { IsAbsoluteUri: true, IsDefaultPort: true, UserInfo: "", Fragment: "" } && address.Scheme == Uri.UriSchemeHttps
        && (Services is [] ? KnownServices : Services).Any(name => address.IdnHost == name || address.IdnHost.EndsWith($".{name}", StringComparison.Ordinal));

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(Contact, UriKind.Absolute, out var contact) || contact.Scheme is not ("https" or "mailto"))
        {
            yield return new($"{Section}:Contact has to start with mailto: or https:", [nameof(Contact)]);
        }

        // Not an address of a computer, and not a whole country: "com" would let everybody in.
        foreach (var name in Services.Where(name => Uri.CheckHostName(name) != UriHostNameType.Dns || !name.Contains('.', StringComparison.Ordinal) || name.Any(char.IsAsciiLetterUpper)))
        {
            yield return new($"{Section}:Services has \"{name}\", which isn't a name such as push.example.com", [nameof(Services)]);
        }
    }

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<PushSettings>
    {
        public ValidateOptionsResult Validate(string? name, PushSettings options) =>
            options.Sender != PushSender.Inbox ? ValidateOptionsResult.Success
            : !environment.IsDevelopment() ? ValidateOptionsResult.Fail($"{Section}:Sender can't be the inbox outside a developer's own computer: nobody would get a notification")
            : options.Inbox is not { IsAbsoluteUri: true, Scheme: "smtp", Port: > 0 } ? ValidateOptionsResult.Fail($"{Section}:Inbox has to be like smtp://inbox:1025")
            : ValidateOptionsResult.Success;
    }
}

internal enum PushSender
{
    /// <summary>Sends them to the phones.</summary>
    WebPush,

    /// <summary>Puts them into the inbox of a developer's own computer, where the emails arrive too.</summary>
    Inbox,
}
