using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <summary>
/// What ISO's codes mean for a payment. ADR 0005 has the table, and names the file of ISO with which this was compared. Whatever isn't
/// here is <see cref="BankSays.Unknown"/>, never a guess.
/// </summary>
internal static class PaymentCodes
{
    /// <summary>Stands for a reason that a bank gave in its own words, and not with a code of ISO.</summary>
    public const string InOwnWords = "?";

    /// <summary>
    /// Such a refusal is about the second message. The first one may have moved the money.
    /// </summary>
    private static readonly HashSet<string> AboutRepeat = ["AM05", "DUPL", "DU01", "DU02", "DU03", "DU04", "DU05"];

    /// <summary>
    /// Reasons that leave no doubt: the bank looked at this payment, and doesn't carry it out. ISO's list has many more. Some
    /// say that something took too long or broke in the middle (AB01 to AB11, ED05, FF10), and by then the money may have moved. And
    /// AM07 says that an authority has blocked the amount, so it may be stuck.
    /// </summary>
    private static readonly HashSet<string> Clear =
    [
        // An account is wrong, closed or blocked, or not made for this.
        "AC01", "AC02", "AC03", "AC04", "AC05", "AC06", "AC07", "AC13", "AC14", "AG01", "AG03", "AG07", "AG08", "NOCM",
        // The amount or the currency, and the bank's limits.
        "AM01", "AM02", "AM03", "AM04", "AM06", "AM11", "AM12", "AM13", "AM14", "AM15", "AM21", "AM23", "CURR", "SL15", "SL16",
        // Who pays or is paid, and the law.
        "BE01", "BE06", "MD07", "RC03", "RC04", "RR04",
        // Somebody cancelled it, or it came too late.
        "CUST", "DS02", "DT05", "TM01",
        // The bank doesn't want to say why.
        "MS02", "MS03",
    ];

    /// <param name="code">Such as <c>ACCC</c>.</param>
    /// <param name="reasons">
    /// Such as <c>AM04</c>, or <see cref="InOwnWords"/>. A bank can give several. A refusal counts only if we know all of them, and
    /// none is about a repeat. One without a reason counts too.
    /// </param>
    /// <param name="canKnowOfArrival">
    /// Whether whoever says it has the recipient's account, or hears from that bank. From anybody else, "it is in the other
    /// account" means no more than "it has left".
    /// </param>
    public static BankSays Read(string code, IReadOnlyList<string> reasons, bool canKnowOfArrival) => code switch
    {
        "ACCC" => canKnowOfArrival ? BankSays.Arrived : BankSays.Settled,
        "ACSC" => BankSays.Settled,
        "RJCT" or "CANC" => reasons.Any(AboutRepeat.Contains) ? BankSays.NotDone : reasons.All(Clear.Contains) ? BankSays.Refused : BankSays.Unknown,
        "BLCK" => BankSays.Blocked,
        "RCVD" or "PDNG" or "PATC" or "ACTC" or "ACCP" or "ACFC" or "ACFW" or "ACSP" or "ACWC" or "ACWP" or "ACPD" => BankSays.NotDone,
        _ => BankSays.Unknown,
    };

    /// <summary>The first reason that the person can do something about.</summary>
    public static WhyRefused WhyOf(IReadOnlyList<string> reasons) => reasons.Select(WhyOf).FirstOrDefault(why => why != WhyRefused.Other);

    private static WhyRefused WhyOf(string reason) => reason switch
    {
        "AM04" => WhyRefused.NotEnoughMoney,
        // The last two are limits for a period: how many payments, and how much in all.
        "AM02" or "AM13" or "AM14" or "AM21" or "AM23" or "SL15" or "SL16" => WhyRefused.OverBankLimit,
        "AC01" or "AC02" or "AC03" or "AC04" or "AC05" or "AC06" or "AC07" or "AG01" => WhyRefused.AccountNotUsable,
        _ => WhyRefused.Other,
    };

    /// <summary>
    /// Why money came back. ISO has a list of its own for that (<c>ExternalReturnReason1Code</c>), and some codes mean something else
    /// there than in a refusal: AC14 is a bank and not an account, and AC16 and AC17 are accounts that nobody may use.
    /// </summary>
    public static WhyRefused WhyBack(string? reason) => reason switch
    {
        "AC01" or "AC03" or "AC04" or "AC06" or "AC07" or "AC16" or "AC17" or "AG01" => WhyRefused.AccountNotUsable,
        _ => WhyRefused.Other,
    };
}
