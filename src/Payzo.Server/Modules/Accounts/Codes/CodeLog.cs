using System.Diagnostics.Metrics;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>Why somebody got no code.</summary>
internal enum CodeRefusal
{
    /// <summary>The number got as many codes as it may.</summary>
    TooManyForNumber,

    /// <summary>Too many wrong codes were typed for the number, and another code would give more tries.</summary>
    TooManyWrongCodes,

    /// <summary>This phone, or its network, asked for too many.</summary>
    TooManyFromHere,

    /// <summary>The code that should have shown who holds the number never went there.</summary>
    WrongReceivedCode,

    /// <summary>The number can't get codes in any way that is switched on.</summary>
    Unreachable,

    /// <summary>The provider is slow, down, or refuses us.</summary>
    NotSent,

    /// <summary>The budget of the day is used up.</summary>
    Paused,

    /// <summary>The request brought no good solution of the bot check.</summary>
    BotCheck,
}

/// <summary>
/// What the operator can see about the codes: log lines and metrics, never with a number or a code. The names are
/// fixed, because alarms are set on them (#56).
/// </summary>
internal sealed partial class CodeLog
{
    /// <summary>The meter with all of them.</summary>
    public const string Meter = "Payzo.Codes";

    private readonly ILogger<CodeLog> _logger;
    private readonly Counter<long> _messages;
    private readonly Counter<long> _reports;
    private readonly Counter<double> _cost;
    private readonly Counter<long> _refusals;
    private readonly Counter<long> _paused;

    public CodeLog(ILogger<CodeLog> logger, IMeterFactory meters)
    {
        _logger = logger;
        var meter = meters.Create(Meter);
        _messages = meter.CreateCounter<long>("payzo.codes.messages", description: "Messages with a code, by channel and result.");
        _reports = meter.CreateCounter<long>("payzo.codes.reports", description: "What Telegram reported about messages later, by result.");
        _cost = meter.CreateCounter<double>("payzo.codes.cost", unit: "USD", description: "What the messages cost, before refunds.");
        _refusals = meter.CreateCounter<long>("payzo.codes.refused", description: "Requests that got no code, by reason.");
        _paused = meter.CreateCounter<long>("payzo.codes.paused", description: "Requests that got no code because the day's budget is used up.");
    }

    public void Finished(CodeChannel channel, Delivery delivery)
    {
        _messages.Add(1, new("channel", $"{channel}"), new("result", $"{delivery.Result}"));
        _cost.Add((double)delivery.CostUsd, new KeyValuePair<string, object?>("channel", $"{channel}"));
        if (delivery.Result == CodeResult.Sent)
        {
            CodeSent(channel);
        }
    }

    public void Reported(CodeChannel channel, CodeResult result) =>
        _reports.Add(1, new("channel", $"{channel}"), new("result", $"{result}"));

    public void Refused(CodeRefusal reason)
    {
        _refusals.Add(1, new KeyValuePair<string, object?>("reason", $"{reason}"));
        if (reason == CodeRefusal.TooManyForNumber)
        {
            TooManyCodes();
        }
        else if (reason is not CodeRefusal.Paused)
        {
            NoCode(reason);
        }
    }

    /// <summary>Bots, or many new people, have used up the day's money. The log says it once, and the metric each time.</summary>
    public void SignUpPaused(bool isFirst, decimal budgetUsd)
    {
        _paused.Add(1);
        if (isFirst)
        {
            SignUpPaused(budgetUsd);
        }
    }

    /// <summary>What was kept for known phones is used up too.</summary>
    public void SignInPaused(bool isFirst, decimal budgetUsd)
    {
        _paused.Add(1);
        if (isFirst)
        {
            SignInPaused(budgetUsd);
        }
    }

    /// <summary>One number used what is kept for known phones too often.</summary>
    public void StillPaused() => _paused.Add(1);

    [LoggerMessage(LogLevel.Information, "A sign-in code was sent. Channel: {Channel}.")]
    private partial void CodeSent(CodeChannel channel);

    [LoggerMessage(LogLevel.Warning, "A phone number got too many sign-in codes and has to wait.")]
    private partial void TooManyCodes();

    [LoggerMessage(LogLevel.Warning, "Somebody asked for a sign-in code and got none: {Reason}.")]
    private partial void NoCode(CodeRefusal reason);

    [LoggerMessage(LogLevel.Critical, "Sign-up is paused until tomorrow: the daily budget of {BudgetUsd} US dollars for codes is used up, except for what is kept for phones that signed in before.")]
    private partial void SignUpPaused(decimal budgetUsd);

    [LoggerMessage(LogLevel.Critical, "Nobody can sign in with a code until tomorrow: all of the daily budget of {BudgetUsd} US dollars for codes is used up.")]
    private partial void SignInPaused(decimal budgetUsd);

    /// <param name="channel">Who refused.</param>
    /// <param name="reason">The provider's own name for it, or the kind of error.</param>
    [LoggerMessage(LogLevel.Error, "{Channel} didn't send a sign-in code: {Reason}.")]
    public partial void ProviderFailed(CodeChannel channel, string reason);

    [LoggerMessage(LogLevel.Warning, "Something that says it is Telegram sent a report without a good signature or a recent time.")]
    public partial void FalseReport();

    [LoggerMessage(LogLevel.Warning, "Telegram reported on a message that isn't ours, or in a way we don't know.")]
    public partial void StrangeReport();
}
