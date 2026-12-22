using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace Payzo.Server.Operations;

/// <summary>
/// Prints one line per log entry, without personal data. What a server prints is kept by the machine or
/// cloud that runs it, and never passes through the collector.
/// </summary>
internal sealed class MaskingConsoleFormatter() : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "masking";

    public override void Write<TState>(
        in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var message = $"{logEntry.LogLevel} {logEntry.Category}: {logEntry.Formatter(logEntry.State, logEntry.Exception)}";
        if (logEntry.Exception is not null)
        {
            message += Environment.NewLine + logEntry.Exception;
        }

        textWriter.WriteLine(PersonalData.Mask(
            message, logEntry.State as IEnumerable<KeyValuePair<string, object?>> ?? []));
    }
}
