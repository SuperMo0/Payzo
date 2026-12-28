using System.Diagnostics.Metrics;
using System.Text.Json;
using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Messages;

/// <summary>What the operator can see of the messages that banks send by themselves. The names never change, because alarms are set on them (#56).</summary>
internal sealed partial class BankMessageLog
{
    public const string Meter = "Payzo.Banks";

    private readonly ILogger<BankMessageLog> _logger;
    private readonly Counter<long> _messages;

    public BankMessageLog(ILogger<BankMessageLog> logger, IMeterFactory meters)
    {
        _logger = logger;
        _messages = meters.Create(Meter).CreateCounter<long>(
            "payzo.banks.messages", description: "Messages that came to the door for banks, by the connection and by what became of them.");
    }

    /// <summary>Strangers get no line in the log, or they could fill it. They are only counted.</summary>
    public void Came(string connection, MessageOutcome outcome) =>
        _messages.Add(1, new("connection", connection), new("outcome", JsonNamingPolicy.KebabCaseLower.ConvertName($"{outcome}")));

    /// <summary>Something of ours didn't work, so the message has to come again.</summary>
    public void Failed(string connection, Exception error)
    {
        Came(connection, MessageOutcome.TryAgain);
        NotTaken(connection, error);
    }

    [LoggerMessage(LogLevel.Error, "A message that {Connection} has sent by itself couldn't be taken. The bank has to bring it again.", EventName = "BankMessageNotTaken")]
    private partial void NotTaken(string connection, Exception error);
}
