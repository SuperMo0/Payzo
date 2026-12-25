namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>For whoever tells people what became of a payment. Only the worker does that, and only it can ask whose payment it is.</summary>
internal interface IPaymentNews
{
    /// <summary>The two people of a payment that an event was about. Go on in a scope for each of them.</summary>
    /// <returns>Null if there is no such payment, as after the database was put back to an earlier time.</returns>
    Task<PaymentPeople?> FindPeopleAsync(Guid payment, CancellationToken cancellationToken);

    /// <summary>What the current customer may know about a payment, as it is now.</summary>
    /// <returns>Null if they know nothing of it, or if somebody has changed this in the database.</returns>
    Task<PaymentNews?> FindAsync(Guid payment, CancellationToken cancellationToken);
}

internal sealed record PaymentPeople(Guid Payer, Guid Recipient);

/// <param name="Step">How it stands: <see cref="PaymentSteps"/>.</param>
/// <param name="IsIncoming">Whether this person gets the money.</param>
/// <param name="Person">The full name of the other one.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Number">What people call the payment's number, as the app shows it.</param>
/// <param name="At">When it was approved.</param>
/// <param name="BackAt">When the money came back.</param>
internal sealed record PaymentNews(string Step, bool IsIncoming, string Person, long Amount, string Number, DateTimeOffset At, DateTimeOffset? BackAt)
{
    /// <summary>Never a name, so it can't end up in a log by accident.</summary>
    public override string ToString() => Step;
}
