using System.Diagnostics.Metrics;
using System.Text.Json;
using Payzo.Server.Modules.Payments.Limits;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <param name="Bank">The payer's bank.</param>
/// <param name="Oldest">When the oldest of them was approved.</param>
internal sealed record UnfinishedPayments(PaymentState State, string Bank, long Count, DateTimeOffset Oldest);

/// <summary>
/// What the operator can see about payments: a log line for each that people have to look at, and metrics, never with anything
/// about a person. The names are fixed, because alarms are set on them (#56). Two of them stay up until somebody has solved the
/// problem: how many payments have no ending yet, and how old the oldest one is. So nobody has to have seen the log line.
/// </summary>
internal sealed partial class PaymentLog
{
    /// <summary>The meter with all of them.</summary>
    public const string Meter = "Payzo.Payments";

    private readonly ILogger<PaymentLog> _logger;
    private readonly Counter<long> _steps;
    private readonly Counter<long> _reports;
    private readonly Counter<long> _overLimit;
    private IReadOnlyList<UnfinishedPayments> _unfinished = [];

    public PaymentLog(ILogger<PaymentLog> logger, IMeterFactory meters, TimeProvider time)
    {
        _logger = logger;
        var meter = meters.Create(Meter);
        _steps = meter.CreateCounter<long>("payzo.payments.steps", description: "Steps that payments took, by the state they came to, the payer's bank and the reason.");
        _reports = meter.CreateCounter<long>("payzo.payments.reported", description: "Payments that people have to look at, by reason and the payer's bank.");
        _overLimit = meter.CreateCounter<long>("payzo.payments.over_limit", description: "Refusals because somebody would send too much, by the limit, and whether it was an intent or its approval.");
        meter.CreateObservableGauge(
            "payzo.payments.unfinished", () => _unfinished.Select(some => new Measurement<long>(some.Count, TagsOf(some))), description: "Payments without an ending now, by state and the payer's bank.");
        meter.CreateObservableGauge(
            "payzo.payments.oldest", () => _unfinished.Select(some => new Measurement<double>((time.GetUtcNow() - some.Oldest).TotalSeconds, TagsOf(some))), unit: "s",
            description: "How long ago the oldest payment without an ending was approved, by state and the payer's bank.");

        static KeyValuePair<string, object?>[] TagsOf(UnfinishedPayments some) => [new("state", some.State.ToText()), new("bank", some.Bank)];
    }

    /// <summary>A payment took a step, or was saved, which is its first.</summary>
    public void Stepped(Payment payment, PaymentState to, PaymentReason? reason) =>
        _steps.Add(1, new("state", to.ToText()), new("bank", payment.FromBank), new("reason", $"{reason}"));

    /// <summary>People have to look at this payment. It comes once for each payment and reason.</summary>
    public void Reported(Payment payment, ReportReason reason)
    {
        _reports.Add(1, new("reason", $"{reason}"), new("bank", payment.FromBank));
        NeedsPeople(payment.Id, reason);
    }

    /// <summary>Somebody would have sent more than they can.</summary>
    /// <param name="at"><c>intent</c> if it was refused before anybody approved it, and <c>payment</c> if it was refused then.</param>
    public void OverLimit(SendingLimitKind limit, string at) => _overLimit.Add(1, new("limit", JsonNamingPolicy.KebabCaseLower.ConvertName($"{limit}")), new("at", at));

    /// <summary>Said once, when the server starts. The settings are in hundredths, so whoever has changed one sees here what it comes to.</summary>
    public void LimitsAre(PaymentsSettings limits) => LimitsAre(limits.MostSentADay / 100m, limits.MostSentAMonth / 100m, limits.MostSentADayToUncheckedNames / 100m);

    /// <summary>What a look into the database has found. Every copy of the server counts all of them.</summary>
    public void Counted(IReadOnlyList<UnfinishedPayments> unfinished) => _unfinished = unfinished;

    [LoggerMessage(LogLevel.Error, "What somebody sees of payment {PaymentId} has no good seal, so nobody sees it. Somebody made or changed record {RecordId} in the database.", EventName = "RecordNotShown")]
    public partial void RecordNotShown(Guid paymentId, Guid recordId);

    [LoggerMessage(LogLevel.Error, "Payment {PaymentId} has no good seal, so its payer gets no receipt. Somebody made or changed it in the database.", EventName = "PayerNotShown")]
    public partial void PayerNotShown(Guid paymentId);

    [LoggerMessage(
        LogLevel.Error, "Payment {PaymentId} is not in the database any more, although its payer still sees it in Activity. Somebody deleted it. There is no receipt for it.",
        EventName = "PaymentGone")]
    public partial void PaymentGone(Guid paymentId);

    [LoggerMessage(
        LogLevel.Information, "One person can send {ADay:N2} lira a day and {AMonth:N2} a month. Of a day's, {Unchecked:N2} can go to accounts whose name nobody can check.",
        EventName = "SendingLimits")]
    private partial void LimitsAre(decimal aDay, decimal aMonth, decimal @unchecked);

    [LoggerMessage(LogLevel.Error, "Payment {PaymentId} needs people to look at it: {Reason}.", EventName = "PaymentNeedsPeople")]
    private partial void NeedsPeople(Guid paymentId, ReportReason reason);
}
