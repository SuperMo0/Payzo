using System.Text.RegularExpressions;

namespace Payzo.Server.Operations;

/// <summary>
/// Finds personal data in text that is about to be printed. The rule is to keep it out of logs in the
/// first place; this catches what slips through. <c>deploy/telemetry/collector.yaml</c> does the same
/// for everything sent to the collector, so change both together.
/// </summary>
internal static partial class PersonalData
{
    private const string Masked = "****";

    // Digits can be Western, Arabic (٠-٩) or Persian (۰-۹), with spaces, dashes or brackets between them.
    private const string Digit = "[0-9٠-٩۰-۹]";
    private const string Between = @"(?:[ \u00A0()+-]|%20){0,3}";

    /// <param name="message">The text.</param>
    /// <param name="values">The named values that are written out in it.</param>
    public static string Mask(string message, IEnumerable<KeyValuePair<string, object?>> values)
    {
        foreach (var (name, value) in values)
        {
            if (PersonalName.IsMatch(name) && value?.ToString() is { Length: > 0 } text)
            {
                message = message.Replace(text, Masked, StringComparison.Ordinal);
            }
        }

        return PhoneNumber.Replace(message, Masked);
    }

    /// <summary>A Syrian mobile number: 9 and eight more digits, after 0, 963, +963, 00963 or nothing.</summary>
    [GeneratedRegex(
        $"(?<=^|[^0-9A-Za-z٠-٩۰-۹]|%[0-9A-F]{{2}})(?:(?:[+]|%2B|[0٠۰]{{2}})?[9٩۹][6٦۶][3٣۳]{Between}[0٠۰]?{Between}|[0٠۰]{Between})?[9٩۹](?:{Between}{Digit}){{8}}",
        RegexOptions.CultureInvariant)]
    private static partial Regex PhoneNumber { get; }

    [GeneratedRegex(
        "phone|mobile|iban|password|secret|token|^(name|code|account)$|(^|[._-])(pin|otp)|(pin|otp)$"
        + "|(customer|person|payer|payee|sender|recipient|holder|owner|first|last|full|display|user)[._-]?name"
        + "|(bank|linked|receiving)[._-]?account|account[._-]?(number|holder|name)|(sms|telegram|verification|sign[._-]?(in|up))[._-]?code",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PersonalName { get; }
}
