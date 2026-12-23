using System.Diagnostics;

namespace Payzo.Server.Modules.Payments;

/// <summary>How a payment stands. docs/adr/0005-payments-and-ledger.md has the table of steps.</summary>
internal enum PaymentState
{
    /// <summary>Saved. The instruction is on its way to the bank.</summary>
    Sending,

    /// <summary>No clear answer yet. Money may have moved.</summary>
    Checking,

    /// <summary>The money left the payer's bank, and nobody has confirmed that it arrived.</summary>
    Settled,

    /// <summary>The money is in the other account. Only this is called "sent".</summary>
    Completed,

    /// <summary>No money left the account.</summary>
    Refused,

    /// <summary>The money left, and all of it came back.</summary>
    Returned,

    /// <summary>The money left, and not all of it arrived or came back. Only staff can say so (#48).</summary>
    Stopped,
}

internal static class PaymentStates
{
    /// <summary>The last four are endings, and an ending is final.</summary>
    public static bool IsEnding(this PaymentState state) => state is PaymentState.Completed or PaymentState.Refused or PaymentState.Returned or PaymentState.Stopped;

    /// <summary>How the tables name it. The migrations have the same words.</summary>
    public static string ToText(this PaymentState state) => state switch
    {
        PaymentState.Sending => "sending",
        PaymentState.Checking => "checking",
        PaymentState.Settled => "settled",
        PaymentState.Completed => "completed",
        PaymentState.Refused => "refused",
        PaymentState.Returned => "returned",
        PaymentState.Stopped => "stopped",
        _ => throw new UnreachableException(),
    };

    public static PaymentState Read(string text) => Enum.GetValues<PaymentState>().Single(state => state.ToText() == text);

    /// <summary>For tables that hold one.</summary>
    public const string OneOfThem = "state in ('sending', 'checking', 'settled', 'completed', 'refused', 'returned', 'stopped')";
}

/// <summary>Why a payment was refused, or came back. The app has the words, and what to do next.</summary>
internal enum PaymentReason
{
    /// <summary>The bank gave none that helps.</summary>
    Other,

    NotEnoughMoney,

    /// <summary>More than the bank itself lets this account send.</summary>
    OverBankLimit,

    /// <summary>One of the two accounts is closed, blocked or not there.</summary>
    AccountNotUsable,

    /// <summary>The payer's bank never got the instruction, and no money left the account.</summary>
    BankNotReached,

    /// <summary>The same, because the bank gives no permission for the account any more, or the person has removed it.</summary>
    LinkEnded,

    /// <summary>
    /// Payzo never sent it, because it has stopped payments at one of the two banks since the approval. It is the same for both, so it doesn't
    /// say which one it was. The payer can often work that out all the same, because they see whether their own account can get money
    /// (ABUSE-3 in the threat model).
    /// </summary>
    NotSentByPayzo,
}
