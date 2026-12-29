using System.Diagnostics;
using Payzo.Server.Modules.Ledger.Contracts;

namespace Payzo.Server.Modules.Ledger;

/// <param name="Account">Such as <c>bank/jasmine/pending</c>.</param>
/// <param name="Amount">In hundredths of a lira. Plus is into the account, minus is out of it.</param>
internal readonly record struct LedgerLine(string Account, long Amount);

/// <summary>An entry of a payment, without its lines.</summary>
/// <param name="Number">Its place among all entries.</param>
/// <param name="Amount">Of the money that this step is about.</param>
/// <param name="At">When it was written.</param>
internal sealed record PastEntry(long Number, string Step, long Amount, DateTimeOffset At); // EF Core fills only classes

/// <summary>What the entries of a payment add up to so far.</summary>
/// <param name="HasBegun">Whether the instruction is on its way, or was.</param>
/// <param name="IsOver">Whether the payment has its ending.</param>
/// <param name="HasLeft">Whether the money left the payer's bank before the payment ended.</param>
/// <param name="Kept">What the recipient has, by all we know.</param>
/// <param name="Waiting">The part of it that came back at the payer's bank, while the recipient's bank hasn't said that it left.</param>
/// <param name="Missing">What left, and neither arrived nor came back.</param>
internal readonly record struct SoFar(bool HasBegun, bool IsOver, bool HasLeft, long Kept, long Waiting, long Missing)
{
    public static SoFar Of(LedgerPayment payment, IEnumerable<PastEntry> entries) => entries.Aggregate(new SoFar(), (before, entry) => entry.Step switch
    {
        "sending" => before with { HasBegun = true },
        "settled" => before with { HasLeft = true },
        "refused" or "returned" => before with { IsOver = true },
        "completed" => before with { IsOver = true, Kept = payment.Amount },
        "stopped" => before with { IsOver = true, Missing = payment.Amount - entry.Amount },
        "arrived" => before with { Kept = before.Missing, Missing = 0 },
        "came-back" or "came-back-whole" when before.Missing > 0 => before with { Missing = before.Missing - entry.Amount },
        "came-back" => before with { Waiting = before.Waiting + entry.Amount },
        "came-back-whole" => before with { Kept = before.Kept - entry.Amount },
        "left-again" => before with { Kept = before.Kept - entry.Amount, Waiting = before.Waiting - entry.Amount },
        var other => throw new UnreachableException($"The ledger has a step \"{other}\" that nobody knows."),
    });

    /// <summary>When the oldest money that is <see cref="Waiting"/> was booked. What the recipient's bank has shown counts for the oldest first.</summary>
    public DateTimeOffset? WaitsSince(IEnumerable<PastEntry> entries)
    {
        var waiting = Waiting;
        return waiting == 0 ? null : entries.Reverse().First(entry => entry.Step == "came-back" && (waiting -= entry.Amount) <= 0).At;
    }
}

/// <summary>Whether money that moved after the end can be booked.</summary>
internal enum Fit
{
    Now,

    /// <summary>The payer's bank hasn't shown yet that it is back.</summary>
    NotYet,

    /// <summary>There isn't so much left, and there never will be.</summary>
    TooMuch,
}

/// <summary>
/// Says which lines a step writes. Each takes back what is no longer pending, and adds what really happened. The examples of
/// ADR 0005 are its tests.
/// </summary>
internal static class EntryLines
{
    /// <summary>What a step is about, for <see cref="PastEntry"/>.</summary>
    public static long AmountOf(LedgerPayment payment, LedgerStep step, SoFar before) => step switch
    {
        LedgerStep.Stopped stopped => stopped.AmountBack,
        LedgerStep.Arrived => before.Missing, // the rest has come back already
        LedgerStep.Moved moved => moved.Amount,
        _ => payment.Amount,
    };

    /// <summary>Whether a payment that has ended has so much that can still move. Nobody else works this out.</summary>
    public static Fit FitOf(LedgerStep.Moved move, SoFar before) => move switch
    {
        LedgerStep.CameBack when before.Missing > 0 => move.Amount <= before.Missing ? Fit.Now : Fit.TooMuch,
        LedgerStep.CameBack => move.Amount <= before.Kept - before.Waiting ? Fit.Now : Fit.TooMuch,
        _ => move.Amount <= before.Waiting ? Fit.Now : move.Amount <= before.Kept ? Fit.NotYet : Fit.TooMuch,
    };

    /// <exception cref="InvalidOperationException">
    /// The step can't come now, or more would come back than there is. That is a case for staff, and no entry.
    /// </exception>
    public static IReadOnlyList<LedgerLine> Of(LedgerPayment payment, LedgerStep step, SoFar before)
    {
        var canCome = step switch
        {
            LedgerStep.Sending => !before.HasBegun,
            LedgerStep.Refused => before is { HasBegun: true, IsOver: false, HasLeft: false },
            LedgerStep.Settled => before is { HasBegun: true, IsOver: false, HasLeft: false },
            LedgerStep.Stopped stopped when stopped.AmountBack < 0 || stopped.AmountBack > payment.Amount => false,
            LedgerStep.Completed or LedgerStep.Returned or LedgerStep.Stopped => before is { HasBegun: true, IsOver: false },
            LedgerStep.Arrived => before.Missing > 0,
            LedgerStep.Moved moved => before.IsOver && moved.Amount >= 0 && FitOf(moved, before) == Fit.Now,
            _ => false,
        };
        if (!canCome)
        {
            throw new InvalidOperationException($"The step \"{step.Name}\" can't come now.");
        }

        var amount = payment.Amount;
        var (pendingHere, final, missing) = ($"bank/{payment.PayerBank}/pending", $"bank/{payment.PayerBank}/final", $"bank/{payment.PayerBank}/missing");
        var (pendingThere, arrived) = ($"bank/{payment.RecipientBank}/pending", $"bank/{payment.RecipientBank}/final");

        // What is still pending from the start. If the money has left already, the entry for that took the first half back.
        LedgerLine[] noLongerPending = [new(pendingHere, before.HasLeft ? 0 : amount), new(pendingThere, -amount)];
        LedgerLine left = new(final, before.HasLeft ? 0 : -amount);

        LedgerLine[] lines = step switch
        {
            LedgerStep.Sending => [new(pendingHere, -amount), new(pendingThere, amount)],
            LedgerStep.Settled => [new(pendingHere, amount), left],
            LedgerStep.Completed => [.. noLongerPending, left, new(arrived, amount), .. FeeFor(amount)],
            LedgerStep.Refused => noLongerPending,
            LedgerStep.Returned => [.. noLongerPending, left, new(final, amount)],
            LedgerStep.Stopped stopped => [.. noLongerPending, left, new(final, stopped.AmountBack), new(missing, amount - stopped.AmountBack)],
            LedgerStep.Arrived => [new(missing, -before.Missing), new(arrived, before.Missing), .. FeeFor(before.Missing)],
            LedgerStep.CameBack back when before.Missing > 0 => [new(final, back.Amount), new(missing, -back.Amount)],
            LedgerStep.CameBack back when back.RecipientBankTellsUs => [new(final, back.Amount), new(pendingThere, -back.Amount)],
            LedgerStep.CameBack back => [new(final, back.Amount), new(arrived, -back.Amount), .. FeeFor(before.Kept - back.Amount)],
            LedgerStep.LeftAgain again => [new(pendingThere, again.Amount), new(arrived, -again.Amount), .. FeeFor(before.Kept - again.Amount)],
            _ => throw new UnreachableException(),
        };
        return [.. lines.Where(line => line.Amount != 0)];

        // Only what the shop keeps counts, so this is the difference to what it owed before.
        IEnumerable<LedgerLine> FeeFor(long kept)
        {
            if (payment.Shop is { } shop)
            {
                var change = Fee.Of(kept, shop.Rate) - Fee.Of(before.Kept, shop.Rate);
                yield return new($"shop/{shop.ShopId}/owed", change);
                yield return new("payzo/earned", -change);
            }
        }
    }
}
