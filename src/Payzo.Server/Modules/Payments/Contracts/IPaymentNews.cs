namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>For whoever tells people what became of a payment. Only the worker does that, and only it can ask whose payment it is.</summary>
internal interface IPaymentNews
{
    /// <summary>The people of a payment that an event was about. Go on in a scope for each of them.</summary>
    /// <returns>Null if there is no such payment, as after the database was put back to an earlier time.</returns>
    Task<PaymentPeople?> FindPeopleAsync(Guid payment, CancellationToken cancellationToken);

    /// <summary>What the current customer may know about a payment, as it is now.</summary>
    /// <returns>Null if they know nothing of it, or if somebody has changed this in the database.</returns>
    Task<PaymentNews?> FindAsync(Guid payment, CancellationToken cancellationToken);

    /// <summary>What the current customer may know about a part of a completed payment that went back.</summary>
    /// <returns>Null if it is the other person's half, or if somebody has changed this in the database.</returns>
    Task<MoneyBackNews?> FindBackAsync(MoneyCameBack what, CancellationToken cancellationToken);
}

/// <param name="Recipient">Null if the money goes to an account that belongs to nobody on Payzo. Then only the payer hears of it.</param>
internal sealed record PaymentPeople(Guid Payer, Guid? Recipient);

/// <param name="Step">How it stands: <see cref="PaymentSteps"/>.</param>
/// <param name="IsIncoming">Whether this person gets the money.</param>
/// <param name="Person">The full name of the other one.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Number">What people call the payment's number, as the app shows it.</param>
/// <param name="At">When it was approved.</param>
/// <param name="BackAt">When the money came back.</param>
/// <param name="IsAccountNotUsable">As in <see cref="MoneyBackNews"/>, if it came back.</param>
internal sealed record PaymentNews(
    string Step, bool IsIncoming, string Person, long Amount, string Number, DateTimeOffset At, DateTimeOffset? BackAt, bool IsAccountNotUsable)
{
    /// <summary>Never a name, so it can't end up in a log by accident.</summary>
    public override string ToString() => Step;
}

/// <param name="IsIncoming">Whether this person had got the money. Then it left their account again, and otherwise it came back to them.</param>
/// <param name="Person">The full name of the other one.</param>
/// <param name="Amount">What went back now, in hundredths of a lira.</param>
/// <param name="Of">What the whole payment was about.</param>
/// <param name="Number">What people call the payment's number, as the app shows it.</param>
/// <param name="At">When the payment was approved.</param>
/// <param name="BackAt">When this part went back.</param>
/// <param name="IsAccountNotUsable">
/// Whether it came back because one of the two accounts can't be used. Otherwise the bank gave no reason that helps. Never true for the recipient.
/// </param>
internal sealed record MoneyBackNews(
    bool IsIncoming, string Person, long Amount, long Of, string Number, DateTimeOffset At, DateTimeOffset BackAt, bool IsAccountNotUsable)
{
    /// <summary>Never a name, so it can't end up in a log by accident.</summary>
    public override string ToString() => Number;
}
