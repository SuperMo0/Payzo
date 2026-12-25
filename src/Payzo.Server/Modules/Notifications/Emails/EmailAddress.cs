using System.Text;
using MimeKit;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// What counts as an email address. MimeKit reads it as RFC 5322 says, and there are no rules of ours about what stands before the @.
/// docs/adr/0011-events-and-messages.md says why it is ASCII there.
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
        if (typed.Trim().Any(HiddenCharacters.BreaksLine) || !MailboxAddress.TryParse(Strict, text, out var mailbox) || mailbox.Address != text)
        {
            return null;
        }

        var address = mailbox.GetAddress(idnEncode: true);
        return address.Length <= MostLetters && Ascii.IsValid(address) && IsOnTheInternet(DomainOf(address)) ? address : null;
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
