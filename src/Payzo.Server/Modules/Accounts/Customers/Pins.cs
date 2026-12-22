using Microsoft.AspNetCore.Identity;
using Payzo.Server.Security;
using Sodium;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <summary>
/// Hashes PINs for Identity with Argon2id, which is slow on purpose. That isn't enough for six digits: whoever steals
/// the database could try all million of them. So the hash is also encrypted, with a key that isn't in the database.
/// </summary>
internal sealed class PinHasher(PersonalDataEncryption encryption) : IPasswordHasher<Customer>
{
    // The second choice of RFC 9106, but in one lane, because libsodium has no more. Each hash says which settings it
    // was made with, so they can be raised for new PINs.
    private const int Passes = 3;
    private const int Memory = 64 * 1024 * 1024;

    public string HashPassword(Customer user, string password) =>
        encryption.Encrypt(PasswordHash.ArgonHashString(password, Passes, Memory).TrimEnd('\0'), Customer.PinHashPlace(user.Id)).Value;

    public PasswordVerificationResult VerifyHashedPassword(Customer user, string hashedPassword, string providedPassword) =>
        PasswordHash.ArgonHashStringVerify(encryption.Decrypt(new(hashedPassword), Customer.PinHashPlace(user.Id)), providedPassword)
            ? PasswordVerificationResult.Success
            : PasswordVerificationResult.Failed;
}

/// <summary>
/// Refuses the first PINs that a thief would try: a pattern of digits, one of the well-known ones, or a part of the
/// person's own phone number.
/// </summary>
internal sealed class ObviousPins(PersonalDataEncryption encryption) : IPasswordValidator<Customer>
{
    // Shapes on a keypad, and other favourites that follow no rule below.
    private static readonly HashSet<string> WellKnown =
    [
        "102030", "123654", "142536", "147258", "147852", "147896", "159357", "159753", "258369", "321456", "321654",
        "357159", "456123", "753159", "753951", "789123", "789456", "852456", "951753", "963852",
    ];

    public Task<IdentityResult> ValidateAsync(UserManager<Customer> manager, Customer user, string? password) =>
        Task.FromResult(
            IsPattern(password!)
            || WellKnown.Contains(password!)
            || encryption.Decrypt(user.Phone, Customer.PhonePlace(user.Id)).Contains(password!, StringComparison.Ordinal)
                ? IdentityResult.Failed(new IdentityError { Code = nameof(ObviousPins) })
                : IdentityResult.Success);

    private static bool IsPattern(string pin)
    {
        var steps = pin.Zip(pin.Skip(1), (digit, next) => (next - digit + 10) % 10);
        return pin.Distinct().Count() <= 2 // 000000, 121212, 111222
            || steps.Distinct().Count() == 1 // 123456, 987654, 246802
            || pin[..3] == pin[3..] // 123123
            || pin[..3].SequenceEqual(pin[3..].Reverse()) // 123321
            || (pin[0] == pin[1] && pin[2] == pin[3] && pin[4] == pin[5]); // 112233
    }
}
