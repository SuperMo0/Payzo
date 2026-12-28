using BankGateway.CoreSystem;

namespace BankGateway.Messages;

/// <summary>What a bank has booked for a payment in one of its own accounts.</summary>
/// <param name="IsPayers">Whether it is in the account of the payer. Otherwise it is in that of the recipient.</param>
/// <param name="Reference">The bank's own, which never changes.</param>
/// <param name="WhyBack">Why the money came back, from ISO's list of return reasons. Null for its way there.</param>
internal sealed record AccountLine(string Account, bool IsPayers, string Reference, decimal Amount, string Currency, DateTimeOffset BookedAt, string? WhyBack)
{
    /// <summary>The money in each account at this bank, and after it what came back.</summary>
    public static IEnumerable<AccountLine> Of(string bank, Booking booking)
    {
        IEnumerable<AccountLine> payers = booking.FromBank == bank ? In(booking.FromAccount, isPayers: true, booking.LineReference, back => back.LineReference) : [];
        IEnumerable<AccountLine> recipients = booking.ToBank == bank ? In(booking.ToAccount, isPayers: false, booking.ArrivalReference, back => back.WithdrawalReference) : [];
        return payers.Concat(recipients);

        IEnumerable<AccountLine> In(string account, bool isPayers, string? reference, Func<BookedReturn, string?> referenceOf)
        {
            if (reference is not null)
            {
                yield return new(account, isPayers, reference, booking.Amount, booking.Currency, booking.BookedAt, WhyBack: null);
            }

            foreach (var back in booking.Returns)
            {
                if (referenceOf(back) is { } own)
                {
                    yield return new(account, isPayers, own, back.Amount, booking.Currency, back.BookedAt, back.Reason);
                }
            }
        }
    }
}
