using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>
/// What somebody approves with a payment: this account, this recipient, this amount and this fee. A phone signs a hash of it, and the payer's bank
/// can work out the same hash from the order that it gets (docs/adr/0004-bank-connection.md, "The approval goes to the bank as proof").
/// </summary>
/// <param name="Uetr">Makes it one certain payment, so nobody can use the signature for a second one like it.</param>
/// <param name="Amount">In hundredths of a lira, like the fee.</param>
/// <param name="Until">After this nobody can approve it any more. So a bank sees how old a signature can be, also if it never heard of the payment before.</param>
internal sealed record PaymentTerms(Guid Uetr, AccountAtBank From, AccountAtBank To, long Amount, long Fee, DateTimeOffset Until)
{
    /// <summary>
    /// Never change this: banks work it out for themselves, and also for payments from years ago. If something has to be added, it gets another type.
    /// </summary>
    private const string Type = "payment-approval-1";

    private static readonly JsonSerializerOptions Canonical = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>An amount as <c>pain.001</c> has it, such as 750.00.</summary>
    public static string TextOf(long hundredths) => Lira.FromHundredths(hundredths).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>A moment, such as 2026-12-29T13:05:12Z. What is smaller than a second is left out.</summary>
    public static string TextOf(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    /// <summary>
    /// The text that is hashed. It is JSON as in RFC 8785: the names are sorted, nothing stands between them, and every value is a text. For letters outside of
    /// ASCII .NET writes something else than that, so no number of an account has any (<see cref="AccountAtBank.IsNumber"/>).
    /// </summary>
    /// <param name="salt">
    /// A secret random number. The payer's phone sees the hash, and there are so few account numbers that a program could try them all until one fits.
    /// Then the payer would know the recipient's. Only the bank gets the salt.
    /// </param>
    public string TextWith(string salt) => JsonSerializer.Serialize(
        new
        {
            amount = TextOf(Amount),
            currency = Lira.Currency,
            fee = TextOf(Fee),
            from = new { account = From.Number, bank = From.Bank },
            salt,
            to = new { account = To.Number, bank = To.Bank },
            type = Type,
            uetr = Uetr,
            until = TextOf(Until),
        },
        Canonical);
}
