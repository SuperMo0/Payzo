using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Modules.Payments;

/// <summary>What holds for payments at every bank. Each bank's own times are with its connection. Checked at start-up.</summary>
internal sealed class PaymentsSettings : IValidatableObject
{
    public const string Section = "Payments";

    /// <summary>
    /// How many phone numbers one customer can look up in a day, without counting one twice. It keeps people from collecting
    /// the names behind phone numbers, so numbers without an account count too. A day ends at three at night in Damascus.
    /// </summary>
    [Range(1, 10_000)]
    public int MostNewPeopleADay { get; init; } = 20;

    /// <summary>
    /// How many payments can be prepared on one phone in an hour. Each is a row in the database, and nobody pays that often. How much
    /// money it is, #37 limits.
    /// </summary>
    [Range(1, 10_000)]
    public int MostIntentsAnHour { get; init; } = 60;

    /// <summary>
    /// How many one customer can prepare in an hour, on all their phones together. It is much higher, so that somebody with a copy
    /// of one phone's cookie can't keep the owner from paying on another one.
    /// </summary>
    [Range(1, 10_000)]
    public int MostIntentsAnHourOnAllPhones { get; init; } = 300;

    /// <summary>
    /// How many payments of one customer can be on their way at the same moment. While a bank is silent, each of them keeps a place
    /// there that others need too.
    /// </summary>
    [Range(1, 1_000)]
    public int MostUnderway { get; init; } = 10;

    /// <summary>
    /// How long after a payment has arrived the app asks "again?" when somebody pays the same amount to the same person. It keeps
    /// people from paying twice by mistake.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00", "1.00:00:00")]
    public TimeSpan AskAgainFor { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How many payments of one copy of the server can wait for the same bank at the same moment.</summary>
    [Range(2, 1_000)]
    public int AtOnceAtOneBank { get; init; } = 16;

    /// <summary>
    /// How many of these places are only for payments that can still be sent and that their bank has never answered about. After a
    /// while it is too late to send one, and asking about others can always wait.
    /// </summary>
    [Range(1, 999)]
    public int KeptForNewPayments { get; init; } = 4;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        KeptForNewPayments >= AtOnceAtOneBank ? [new("Not all places at a bank can be for new payments.", [nameof(KeptForNewPayments), nameof(AtOnceAtOneBank)])] : [];
}
