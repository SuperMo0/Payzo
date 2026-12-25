using System.Security.Cryptography;
using System.Text;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// Everything about an address or a code that is kept or counted goes through here. So the servers and the worker do it in the same way,
/// and none of it is ever in plain text (docs/adr/0002-keys-and-encryption.md).
/// </summary>
internal sealed class EmailSecrets(PersonalDataEncryption encryption, KeyedHash hash, NotificationsLog log)
{
    public EncryptedText Lock(string address, Guid customer) => encryption.Encrypt(address, PlaceOf(customer));

    public EncryptedText LockNew(string address, Guid customer) => encryption.Encrypt(address, NewPlaceOf(customer));

    /// <returns>Null if somebody has moved or changed it in the database.</returns>
    public string? Open(Email email) => Open(email.Address, PlaceOf(email.CustomerId), email.CustomerId);

    /// <returns>Null if somebody has moved or changed it in the database.</returns>
    public string? Open(NewEmail email) => Open(email.Address, NewPlaceOf(email.CustomerId), email.CustomerId);

    /// <summary>What is kept of a code. It counts for this one only, so somebody else's hash is of no use.</summary>
    public string HashOfCode(Guid code, string digits) => hash.Of("email-code", $"{code}/{digits}").Length > 0 ? digits : "";

    /// <summary>In the same time for every code, so nobody can measure how much of theirs is right.</summary>
    public bool IsCode(NewEmail email, string digits) => email.CodeHash is { } expected
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(HashOfCode(email.CodeId, digits)));

    /// <summary>For counting how many emails go to a mailbox.</summary>
    /// <param name="address">Any way to write it.</param>
    /// <param name="askedBy">
    /// If only what this person asks for is counted. Then it is another one for each person, so that nothing in Redis says that two of them have the
    /// same address.
    /// </param>
    public string HashOfMailbox(string address, Guid? askedBy = null) => hash.Of("email-limit", $"{askedBy}/{EmailAddress.MailboxOf(address)}");

    /// <summary>For what somebody approves. It stands in the log, so it is another one for each customer, also for the same address.</summary>
    public string HashForApproval(string address, Guid customer) => hash.Of("email-approval", $"{customer}/{address}");

    private string? Open(EncryptedText address, string place, Guid customer)
    {
        try
        {
            return encryption.Decrypt(address, place);
        }
        catch (CryptographicException)
        {
            log.EmailNotReadable(customer);
            return null;
        }
    }

    private static string PlaceOf(Guid customer) => $"notifications.emails.address/{customer}";

    private static string NewPlaceOf(Guid customer) => $"notifications.new_emails.address/{customer}";
}
