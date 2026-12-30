namespace BankGateway.CoreSystem;

/// <summary>
/// What the gateway needs from the bank's own system. A bank writes this once, and README.md beside this project says how.
/// The gateway does everything else: certificates, signatures, repeats and time limits.
/// </summary>
/// <remarks>
/// <para>
/// The bank's system doesn't have to trust the gateway. A customer chooses an account on the bank's own page, and the
/// bank's system notes that as a <em>link</em>. The gateway gets only its reference. It can use the accounts behind such
/// links and no others, and it can end a link but never make one.
/// </para>
/// <para>Amounts are decimals with at most two places, as in the bank's own books and in ISO 20022.</para>
/// </remarks>
public interface ICoreSystem
{
    /// <summary>Finds who made a link, and for which account.</summary>
    /// <returns>Null if there is no such link (any more).</returns>
    Task<Person?> FindPersonAsync(string link, CancellationToken cancellationToken);

    /// <summary>Reads what can be spent now from the account behind a link.</summary>
    /// <returns>Null if there is no such link (any more).</returns>
    Task<Balance?> ReadBalanceAsync(string link, CancellationToken cancellationToken);

    /// <summary>
    /// Finds whose account a number is, so that a payer sees it before paying. It needs no link. If the bank's system doesn't answer, throw: "there is
    /// no such account" is something that the payer reads. Throw also if this partner has asked too often: then nobody has looked.
    /// </summary>
    /// <param name="partner">Who asks, by the partner's id in the settings. A bank can count for each, and not tell one of them any name.</param>
    Task<NameAnswer> FindNameAsync(string partner, string accountNumber, CancellationToken cancellationToken);

    /// <summary>
    /// Moves money once. The same reference of the same partner with the same content again moves nothing, and gets the first
    /// booking, also after the link has ended. The bank's system stores both in the same step as the booking, and checks its
    /// own limits and the order's <see cref="BookingOrder.NotAfter"/> there.
    /// </summary>
    /// <remarks>
    /// Answer only what is certain. If the bank's system doesn't answer, throw: the gateway then knows that the order may still
    /// be waiting there, and calls nothing refused before its time is over. It can send the same order again meanwhile.
    /// </remarks>
    Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken);

    /// <summary>
    /// Finds what was booked for this partner with this reference: money that left this bank, or that arrived here from
    /// another one, and what came back of it. If the bank's system doesn't answer, throw.
    /// </summary>
    /// <returns>Null if nothing was.</returns>
    Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken);

    /// <summary>
    /// Lists what was booked through the gateway on one day, by the bank's own calendar, the oldest first. An earlier payment is
    /// among it if something of it came back on that day. If a partner hears by itself what happens to its payments, the gateway asks for this every
    /// few minutes.
    /// </summary>
    Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken);

    /// <summary>Ends a link, because the customer didn't agree in the end or took it back. It does no harm to end it twice.</summary>
    Task EndLinkAsync(string link, CancellationToken cancellationToken);
}

/// <param name="Id">The bank's own reference for this person. It never changes, and never belongs to somebody else later.</param>
/// <param name="Name">As the bank has checked it.</param>
/// <param name="PhoneNumber">In its international form, such as +963944123456. The gateway tells nobody, and only says whether a number is this one.</param>
/// <param name="BornOn">Null if the bank doesn't share it. The gateway says only whether the person is 18.</param>
/// <param name="AccountNumber">The account behind the link.</param>
public sealed record Person(string Id, string Name, string PhoneNumber, DateOnly? BornOn, string AccountNumber);

/// <param name="Currency">Its ISO 4217 code, such as SYP.</param>
public sealed record Balance(decimal Amount, string Currency);

/// <param name="Name">The full name, or the part of it that the bank wants to show. Up to 140 characters. Only with <see cref="NameOutcome.Told"/>.</param>
public sealed record NameAnswer(NameOutcome Outcome, string? Name = null);

public enum NameOutcome
{
    /// <summary>The payer sees the name.</summary>
    Told,

    /// <summary>There is such an account, and the bank doesn't say whose it is. The payer reads that nobody has checked the name, and can send less.</summary>
    NotTold,

    /// <summary>There is no such account, or none that anybody can pay into.</summary>
    NoSuchAccount,
}

/// <param name="Partner">Who ordered it, by the partner's id in the settings. Two partners can use the same reference for two payments.</param>
/// <param name="Reference">Says which of the partner's payments this is, up to 35 characters.</param>
/// <param name="FromLink">The link of the person who pays.</param>
/// <param name="ToBank">The bank of the recipient, by its id in the settings. It can be this one.</param>
/// <param name="NotAfter">
/// The bank's system doesn't move the money any more after this. It has to look right before it books, and not when the order
/// comes in: an order can wait in a queue, and the partner tells the person that nothing happened.
/// </param>
public sealed record BookingOrder(
    string Partner, string Reference, string FromLink, string ToBank, string ToAccount, decimal Amount, string Currency, DateTimeOffset NotAfter);

/// <param name="Partner">Who ordered it.</param>
/// <param name="LineReference">
/// The bank's own reference for the line in the payer's account. It is the same in every answer and report. Null if that
/// account is at another bank.
/// </param>
/// <param name="ArrivalReference">The same for the line in the recipient's account. Null also if the money never got there.</param>
/// <param name="HasArrived">
/// Whether this bank knows that the money got into the recipient's account. Often the payer's bank learns only that it has left. Once
/// it is true it stays so, also if the money comes back later.
/// </param>
/// <param name="Returns">What has come back of it by now, the oldest first.</param>
public sealed record Booking(
    string Partner, string Reference, string FromBank, string FromAccount, string ToBank, string ToAccount, decimal Amount, string Currency,
    string? LineReference, string? ArrivalReference, DateTimeOffset BookedAt, bool HasArrived, IReadOnlyList<BookedReturn> Returns);

/// <summary>Money of a payment that came back, for example because the account there is closed, or after a recall.</summary>
/// <param name="LineReference">The bank's own reference for the line with which it is back in the payer's account. Null if that is at another bank.</param>
/// <param name="WithdrawalReference">
/// The same for the line with which it left the recipient's account again. Null if that is at another bank, or if it never got there.
/// </param>
/// <param name="Reason">Why, from ISO's list of return reasons (<c>ExternalReturnReason1Code</c>), such as AC04.</param>
public sealed record BookedReturn(string? LineReference, string? WithdrawalReference, decimal Amount, string Reason, DateTimeOffset BookedAt);

/// <param name="Booking">What is booked under this reference, now or from before. Null if nothing is.</param>
public sealed record BookingAnswer(BookingOutcome Outcome, Booking? Booking = null);

public enum BookingOutcome
{
    /// <summary>The money has moved, once.</summary>
    Booked,

    NotEnoughMoney,

    /// <summary>
    /// More than the bank lets a gateway move in a day, from this account or from all together. The bank sets both limits
    /// in its own system, where the gateway can't change them.
    /// </summary>
    OverLimit,

    /// <summary>There is no such link, or no account to pay to.</summary>
    UnknownAccount,

    /// <summary>This partner used this reference before for something else.</summary>
    ReferenceTaken,

    /// <summary>It came to its turn after <see cref="BookingOrder.NotAfter"/>.</summary>
    TooLate,
}
