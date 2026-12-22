using System.Text;
using Microsoft.Extensions.Options;
using Payzo.Server.Security;
using Sodium;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <summary>
/// Hashes PINs with Argon2id, which is slow on purpose. That isn't enough for six digits: whoever steals the
/// database could try all million of them. So the hash is also encrypted, with a key that isn't in the database.
/// </summary>
internal sealed class Pins(IOptions<Keys> keys)
{
    // OWASP asks for at least 19 MiB and 2 passes. This library starts at 3. Each hash says which settings
    // it was made with, so they can be raised for new PINs.
    private const int Passes = 3;
    private const int Memory = 19 * 1024 * 1024;

    private readonly Encryption _encryption = new(keys.Value.Pins);

    public EncryptedText Hash(string pin, Guid customerId) =>
        _encryption.Encrypt(PasswordHash.ArgonHashString(pin, Passes, Memory).TrimEnd('\0'), Customer.PinHashPlace(customerId));

    public bool IsRight(string pin, EncryptedText hash, Guid customerId) =>
        PasswordHash.ArgonHashStringVerify(_encryption.Decrypt(hash, Customer.PinHashPlace(customerId)), pin);

    /// <summary>
    /// Whether it is one of the first PINs a thief would try: a digit pattern, one of the well-known ones,
    /// or a part of the person's own phone number.
    /// </summary>
    public static bool IsObvious(string pin, PhoneNumber phone)
    {
        var steps = pin.Zip(pin.Skip(1), (digit, next) => (next - digit + 10) % 10).ToArray();
        return pin.Distinct().Count() <= 2 // 000000, 121212, 111222
            || steps.Distinct().Count() == 1 // 123456, 987654, 246802
            || pin[..3] == pin[3..] // 123123
            || pin[..3].SequenceEqual(pin[3..].Reverse()) // 123321
            || (pin[..2] == pin[2..4] && pin[2..4] == pin[4..]) // 454545
            || (pin[0] == pin[1] && pin[2] == pin[3] && pin[4] == pin[5]) // 112233
            || WellKnown.Contains(pin)
            || phone.International.Contains(pin, StringComparison.Ordinal);
    }

    // Shapes on a keypad, and other favourites that follow no rule above.
    private static readonly HashSet<string> WellKnown =
    [
        "102030", "123654", "142536", "147258", "147852", "147896", "159357", "159753", "258369", "321456", "321654",
        "357159", "369258", "456123", "456789", "741852", "753159", "753951", "789123", "789456", "852456", "951753", "963852",
    ];
}
