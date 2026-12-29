using System.Diagnostics.CodeAnalysis;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>What a bank is told about a payment. It never changes, however often it is sent.</summary>
/// <param name="Id">The payment's id. The bank sees it as the <c>EndToEndId</c>, without hyphens.</param>
/// <param name="Uetr">The second reference, which goes along from bank to bank. ISO wants a UUID of version 4.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Fee">What the payer pays on top, in hundredths.</param>
/// <param name="ApprovedWith">What the person approved it with. Payzo has checked it.</param>
/// <param name="ApprovedAt">When that was.</param>
/// <param name="Signed">What their phone signed, if it was a passkey. Only sending the order needs it, so it is gone once the bank has the order.</param>
internal sealed record PaymentOrder(
    Guid Id, Guid Uetr, AccountAtBank From, AccountAtBank To, long Amount, long Fee, ApprovedWith ApprovedWith, DateTimeOffset ApprovedAt, SignedApproval? Signed);

/// <param name="Bank">The bank's id in the settings.</param>
internal sealed record AccountAtBank(string Bank, string Number)
{
    /// <summary>
    /// Whether this can be the number of an account. ISO has room for 34 characters. They are plain ones, because a phone signs a hash of them, and every bank
    /// has to get the same hash (<see cref="PaymentTerms"/>).
    /// </summary>
    public static bool IsNumber([NotNullWhen(true)] string? text) => text is { Length: > 0 and <= 34 } && text.All(letter => letter is >= ' ' and <= '~');

    /// <summary>Never the number, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"an account at {Bank}";
}

/// <summary>Which of the two banks of a payment is asked. It can speak only about its own account.</summary>
internal enum PaymentSide
{
    /// <summary>It says how the payment stands, what left, and what came back.</summary>
    Payer,

    /// <summary>It says what arrived.</summary>
    Recipient,
}

/// <summary>How a payment stands, by the word of the payer's bank. ISO's codes stay with the connection.</summary>
internal enum BankSays
{
    /// <summary>
    /// Nothing that helps: the bank is still at it, or speaks about a repeat of the instruction and not about the payment.
    /// </summary>
    NotDone,

    /// <summary>The money has left, and the bank knows no more.</summary>
    Settled,

    /// <summary>The money is in the other account. Only somebody who can know that is believed.</summary>
    Arrived,

    /// <summary>The bank doesn't carry it out. Whether money had left by then, the lines say.</summary>
    Refused,

    /// <summary>The money is stuck: it neither arrives nor comes back. People have to look at it.</summary>
    Blocked,

    /// <summary>A code that we don't know. People have to look at it.</summary>
    Unknown,
}

/// <summary>Why a bank refused, or why money came back, as far as the person can do something about it.</summary>
internal enum WhyRefused
{
    Other,
    NotEnoughMoney,

    /// <summary>More than the bank itself lets this account send.</summary>
    OverBankLimit,

    /// <summary>One of the two accounts is closed, blocked or not there.</summary>
    AccountNotUsable,
}

/// <summary>A bank's signed answer to our question about one payment. All of it is from the same moment.</summary>
/// <param name="IsKnown">
/// False if the bank says that it never got this payment. That isn't a refusal: an instruction can still be on its way
/// (docs/adr/0005-payments-and-ledger.md).
/// </param>
/// <param name="Says">Always <see cref="BankSays.NotDone"/> from the recipient's bank.</param>
/// <param name="Code">What it wrote, for the record: ISO's code and reason, such as <c>RJCT AM04</c>.</param>
/// <param name="Lines">What it booked in its account of this payment.</param>
internal sealed record PaymentAtBank(bool IsKnown, BankSays Says, WhyRefused Why, string? Code, IReadOnlyList<LineAtBank> Lines)
{
    public static PaymentAtBank NotKnown { get; } = new(IsKnown: false, BankSays.NotDone, WhyRefused.Other, Code: null, []);
}

/// <param name="Reference">The bank's own reference for this line, the same in every answer.</param>
/// <param name="Amount">In hundredths of a lira. Plus is into the account, minus is out of it.</param>
/// <param name="BookedAt">When the bank booked it. Null if it says only the day, or nothing.</param>
/// <param name="WhyBack">Why the money came back, if this is such a line and the bank says it.</param>
internal readonly record struct LineAtBank(string Reference, long Amount, DateTimeOffset? BookedAt = null, WhyRefused WhyBack = WhyRefused.Other);
