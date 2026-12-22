using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Modules.Payments;

/// <summary>What holds for payments at every bank. Each bank's own times are with its connection. Checked at start-up.</summary>
internal sealed class PaymentsSettings
{
    public const string Section = "Payments";

    /// <summary>
    /// How many phone numbers one customer can look up in a day, without counting one twice. It keeps people from collecting
    /// the names behind phone numbers, so numbers without an account count too. A day ends at three at night in Damascus.
    /// </summary>
    [Range(1, 10_000)]
    public int MostNewPeopleADay { get; init; } = 20;

    /// <summary>
    /// How long after a payment has arrived the app asks "again?" when somebody pays the same amount to the same person. It keeps
    /// people from paying twice by mistake.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00", "1.00:00:00")]
    public TimeSpan AskAgainFor { get; init; } = TimeSpan.FromMinutes(10);
}
