using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Payzo.Server.Modules.Notifications.Phones;

/// <summary>Where a browser gets its notifications, exactly as its <c>PushSubscription.toJSON()</c> says it.</summary>
/// <param name="Endpoint">The address. Payzo sends there only if it is that of a service that it knows (<see cref="PushSettings"/>).</param>
/// <param name="ExpirationTime">When the browser gives it up, in milliseconds since 1970. No browser says one today, and we don't need it: the service tells us when it is over.</param>
/// <param name="Keys">What a notification is locked with, so that only this browser can read it (RFC 8291).</param>
internal sealed record Subscription(
    [property: Required, MaxLength(2048)] string Endpoint, double? ExpirationTime, [property: JsonRequired] SubscriptionKeys Keys)
{
    /// <summary>Never the address, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <param name="P256dh">The browser's public key.</param>
/// <param name="Auth">16 random bytes.</param>
internal sealed record SubscriptionKeys([property: Required, MaxLength(100)] string P256dh, [property: Required, MaxLength(50)] string Auth) : IValidatableObject
{
    private const int AuthLength = 16;

    /// <summary>With keys that are none, every notification for this phone would fail later, when nobody can tell them any more.</summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!PushKeys.IsPublicKey(P256dh))
        {
            yield return new("This isn't a browser's public key.", [nameof(P256dh)]);
        }

        if (!Base64Url.IsValid(Auth, out var length) || length != AuthLength)
        {
            yield return new($"This isn't {AuthLength} bytes in base64url.", [nameof(Auth)]);
        }
    }

    public override string ToString() => "****";
}
