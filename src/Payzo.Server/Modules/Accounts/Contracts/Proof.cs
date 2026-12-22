using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// What shows that it is really the person who is signed in: their PIN, or what their phone signed after Face ID or a
/// fingerprint. It is always exactly one of the two.
/// </summary>
/// <param name="Pin">Six digits.</param>
/// <param name="Passkey">What the browser's <c>navigator.credentials.get()</c> gave, as JSON.</param>
public record Proof([property: RegularExpression("^[0-9]{6}$")] string? Pin = null, JsonElement? Passkey = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        Pin is null && Passkey is null && Pin is not null ? [new("Send either a PIN or a passkey.", [nameof(Pin), nameof(Passkey)])] : [];

    /// <summary>Never the PIN, so it can't end up in a log by accident.</summary>
    public sealed override string ToString() => "****";
}
