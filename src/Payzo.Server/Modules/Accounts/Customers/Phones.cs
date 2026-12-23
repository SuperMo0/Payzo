using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Security;
using PhoneNumbers;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <summary>A mobile number that may sign up, always written the same way, such as +963944123456.</summary>
internal sealed record PhoneNumber(string International)
{
    /// <summary>For the person's own screen: +963••••••456.</summary>
    public string Masked => International[..4] + new string('•', International.Length - 7) + International[^3..];

    /// <summary>Never the number, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <summary>
/// Reads phone numbers the way people type them, and makes the keyed hash that finds a customer by theirs.
/// Google's library knows how numbers are written in every country, also in Arabic and Persian digits.
/// </summary>
internal sealed class Phones(IOptions<SignInOptions> options, KeyedHash hash)
{
    private static readonly PhoneNumberUtil Library = PhoneNumberUtil.GetInstance();

    public static bool IsCountry(string country) => Library.GetSupportedRegions().Contains(country);

    /// <summary>Accepts only mobile numbers of the allowed country.</summary>
    public bool TryRead(string typed, [NotNullWhen(true)] out PhoneNumber? phone)
    {
        phone = null;
        // The library would read "0944 CALL ME" as the keys that carry these letters.
        if (typed.Any(char.IsLetter))
        {
            return false;
        }

        try
        {
            // What begins with the country's code is never a number without its 0. The library would take "963944123", where three digits are
            // missing, for 0963 944 123, and that is somebody else.
            var digits = PhoneNumberUtil.NormalizeDigitsOnly(typed);
            var hasCode = digits.StartsWith($"{Library.GetCountryCodeForRegion(options.Value.Country)}", StringComparison.Ordinal);
            var number = Library.Parse(hasCode ? $"+{digits}" : typed, options.Value.Country);
            if (Library.IsValidNumberForRegion(number, options.Value.Country)
                && Library.GetNumberType(number) is PhoneNumberType.MOBILE or PhoneNumberType.FIXED_LINE_OR_MOBILE)
            {
                phone = new(Library.Format(number, PhoneNumberFormat.E164));
            }
        }
        catch (NumberParseException)
        {
            // Not a phone number at all.
        }

        return phone is not null;
    }

    public string Lookup(PhoneNumber phone) => hash.Of("phone-lookup", phone.International);
}
