using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>
/// How long Payzo sends a payment, how often it asks, and when it gives up waiting. These are the times of ADR 0005, for the
/// test banks. A real bank can have others, in the settings of its connection.
/// </summary>
internal sealed class PaymentTimes
{
    /// <summary>
    /// How long after the approval an instruction can still be sent. Nobody wants a payment that leaves the bank when they
    /// have long given up.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:10", "01:00:00")]
    public TimeSpan SendFor { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>After this without a clear answer, the person reads that we are checking.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan ClearAnswerWithin { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How often Payzo asks in the beginning, while the person is watching.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:01:00")]
    public TimeSpan AskAtFirstEvery { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long the beginning is.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan AtFirstFor { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>How often after that, for a day.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan AskThenEvery { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>And how often from then on, until there is an ending.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan AskAfterADayEvery { get; init; } = TimeSpan.FromHours(1);

    /// <summary>
    /// From when "I don't know this payment" means that the bank never had it. By then, the last instruction must have run
    /// out, or it could still arrive. The settings are checked for that.
    /// </summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan UnknownCountsAfter { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>How long a bank remembers a payment at least. After that, "I don't know it" means nothing again.</summary>
    [Range(typeof(TimeSpan), "1.00:00:00", "3650.00:00:00")]
    public TimeSpan RemembersFor { get; init; } = TimeSpan.FromDays(90);

    /// <summary>After this without an ending, people have to look at it.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "30.00:00:00")]
    public TimeSpan ReportAfter { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long it usually takes until money that has left this bank is in the other account, or until money from another bank
    /// is in an account here. The app tells people. Null if nobody knows.
    /// </summary>
    [Range(typeof(TimeSpan), "00:01:00", "30.00:00:00")]
    public TimeSpan? UsuallyArrivesWithin { get; init; }

    /// <summary>
    /// How long after the money has left it is still normal that nobody has confirmed its arrival. After that, the app says that
    /// we don't know, and Payzo asks once a day.
    /// </summary>
    public TimeSpan NormalFor => UsuallyArrivesWithin ?? TimeSpan.FromDays(1);

    /// <param name="age">How long ago the payment was approved.</param>
    /// <returns>How long to wait before asking again.</returns>
    public TimeSpan WaitAt(TimeSpan age) => age < AtFirstFor ? AskAtFirstEvery : age < TimeSpan.FromDays(1) ? AskThenEvery : AskAfterADayEvery;
}
