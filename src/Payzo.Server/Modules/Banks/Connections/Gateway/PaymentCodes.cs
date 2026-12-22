using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <summary>
/// What ISO's codes mean for a payment. ADR 0005 has the table, and says where the list comes from. Whatever isn't here is
/// <see cref="BankSays.Unknown"/>, never a guess.
/// </summary>
internal static class PaymentCodes
{
    /// <param name="code">Such as <c>ACCC</c>.</param>
    /// <param name="reason">Such as <c>AM04</c>.</param>
    /// <param name="canKnowOfArrival">
    /// Whether whoever says it has the recipient's account, or hears from that bank. From anybody else, "it is in the other
    /// account" means no more than "it has left".
    /// </param>
    public static BankSays Read(string code, string? reason, bool canKnowOfArrival) => code switch
    {
        "ACCC" => canKnowOfArrival ? BankSays.Arrived : BankSays.Settled,
        "ACSC" => BankSays.Settled,
        "RJCT" when IsAboutRepeat(reason) => BankSays.NotDone,
        "RJCT" or "CANC" => BankSays.Refused,
        "BLCK" => BankSays.Blocked,
        "RCVD" or "PDNG" or "PATC" or "ACTC" or "ACCP" or "ACFC" or "ACFW" or "ACSP" or "ACWC" or "ACWP" or "ACPD" => BankSays.NotDone,
        _ => BankSays.Unknown,
    };

    public static WhyRefused WhyOf(string? reason) => reason switch
    {
        "AM04" => WhyRefused.NotEnoughMoney,
        "AM02" or "AM13" or "AM14" or "AM21" or "AM23" => WhyRefused.OverBankLimit,
        "AC01" or "AC02" or "AC03" or "AC04" or "AC05" or "AC06" or "AC07" or "AG01" => WhyRefused.AccountNotUsable,
        _ => WhyRefused.Other,
    };

    /// <summary>Such a refusal is about the second message. The first one may have moved the money.</summary>
    private static bool IsAboutRepeat(string? reason) => reason is "AM05" or "DUPL" or "DU01" or "DU02" or "DU03" or "DU04" or "DU05";
}
