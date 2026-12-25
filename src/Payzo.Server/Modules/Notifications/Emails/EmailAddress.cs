using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using MimeKit;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// What counts as an email address. MimeKit reads it as RFC 5322 says. Of what stands before the @, only its plain form counts, the "dot-atom"
/// (3.2.3). docs/adr/0011-events-and-messages.md says why it has no quotes there, and only ASCII.
/// </summary>
internal static class EmailAddress
{
    /// <summary>What fits between the brackets of SMTP (RFC 5321, 4.5.3.1.3).</summary>
    private const int MostLetters = 254;

    private static readonly ParserOptions Strict = new() { AddressParserComplianceMode = RfcComplianceMode.Strict, AllowUnquotedCommasInAddresses = false };

    /// <returns>The address as every mail server understands it, or null if this isn't exactly one, without anything around it.</returns>
    public static string? Read(string typed)
    {
        // Marks that turn text come along when somebody copies an address from a page in Arabic. Nobody sees them, and no address has one.
        var text = HiddenCharacters.RemoveFrom(typed.Trim()).Trim(' ', '\u200E', '\u200F', '\u061C');
        if (typed.Trim().Any(HiddenCharacters.BreaksLine) || text.Any(IsHidden) || text.AsSpan().ContainsAny('"', '\\') || !IsOne(text, out var mailbox))
        {
            return null;
        }

        // Read once more, because the domain is another text now. A full stop of Chinese at its end becomes a dot, which MailKit would leave out.
        var address = mailbox.GetAddress(idnEncode: true);
        return address.Length <= MostLetters && Ascii.IsValid(address) && IsOnTheInternet(DomainOf(address)) && IsOne(address, out _) ? address : null;

        // Without data about languages, as in production, .NET would make another domain of these than with it.
        static bool IsHidden(char letter) => char.GetUnicodeCategory(letter) is UnicodeCategory.Format;

        static bool IsOne(string address, [NotNullWhen(true)] out MailboxAddress? mailbox) => MailboxAddress.TryParse(Strict, address, out mailbox) && mailbox.Address == address;
    }

    public static string DomainOf(string address) => address[(address.LastIndexOf('@') + 1)..];

    /// <summary>
    /// For counting only: the mailbox where this most likely ends up. Many providers ignore capital letters, and take what stands behind a
    /// plus sign for a note of the owner (RFC 5233). Otherwise somebody could write to the same stranger again and again.
    /// </summary>
    public static string MailboxOf(string address)
    {
        var name = address[..address.LastIndexOf('@')];
        return $"{(name.IndexOf('+', StringComparison.Ordinal) is > 0 and var plus ? name[..plus] : name)}@{DomainOf(address)}".ToUpperInvariant();
    }

    /// <summary>Not the name of a computer in our own network, and not a number.</summary>
    private static bool IsOnTheInternet(string domain) => Uri.CheckHostName(domain) == UriHostNameType.Dns && domain.Contains('.', StringComparison.Ordinal);
}
