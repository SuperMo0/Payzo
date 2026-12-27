using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Modules.Payments;

/// <summary>What holds for payments at every bank. Each bank's own times are with its connection. Checked at start-up.</summary>
internal sealed class PaymentsSettings : IValidatableObject
{
    public const string Section = "Payments";

    /// <summary>
    /// No limit is higher than this, whatever the settings say: a million lira a day, and five million a month. It leaves room to raise
    /// today's limits to more than ten times as much. Two zeros too many are more, and then the server doesn't start.
    /// </summary>
    private const long HighestADay = 100_000_000;

    private const long HighestAMonth = 500_000_000;

    /// <summary>
    /// How many phone numbers one customer can look up in a day, without counting one twice. It keeps people from collecting
    /// the names behind phone numbers, so numbers without an account count too. A day ends at three at night in Damascus.
    /// </summary>
    [Range(1, 10_000)]
    public int MostNewPeopleADay { get; init; } = 20;

    /// <summary>
    /// How many QR codes one customer can scan in a day, without counting one twice. Nobody can guess a code, so this only keeps somebody
    /// from trying for long.
    /// </summary>
    [Range(1, 10_000)]
    public int MostNewCodesADay { get; init; } = 100;

    /// <summary>How often somebody can ask for their own QR code in an hour. The app asks when they open the page with it.</summary>
    [Range(1, 10_000)]
    public int MostOwnCodesAnHour { get; init; } = 120;

    /// <summary>
    /// How much one customer can send in a day, from all their accounts together. Like every amount it is in hundredths of a lira,
    /// so this is 50,000 lira. A day begins at midnight in Damascus.
    /// </summary>
    [Range(1, HighestADay)]
    public long MostSentADay { get; init; } = 5_000_000;

    /// <summary>The same for a month, which begins with its first day in Damascus: 300,000 lira.</summary>
    [Range(1, HighestAMonth)]
    public long MostSentAMonth { get; init; } = 30_000_000;

    /// <summary>
    /// How much of that can go in a day to accounts whose bank can't say whose they are: 5,000 lira. Whoever mistypes such a
    /// number pays a stranger, and no name warns them.
    /// </summary>
    [Range(1, HighestADay)]
    public long MostSentADayToUncheckedNames { get; init; } = 500_000;

    /// <summary>
    /// How many payments can be prepared on one phone in an hour. Each is a row in the database, and nobody pays that often. How much
    /// money it is has a limit of its own (<see cref="MostSentADay"/>).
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

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (KeptForNewPayments >= AtOnceAtOneBank)
        {
            yield return new("Not all places at a bank can be for new payments.", [nameof(KeptForNewPayments), nameof(AtOnceAtOneBank)]);
        }

        if (MostSentADay > MostSentAMonth)
        {
            yield return new("Nobody can send more in a day than in a month.", [nameof(MostSentADay), nameof(MostSentAMonth)]);
        }

        if (MostSentADayToUncheckedNames > MostSentADay)
        {
            yield return new("Nobody can send more to unchecked names than to everybody.", [nameof(MostSentADayToUncheckedNames), nameof(MostSentADay)]);
        }
    }
}
