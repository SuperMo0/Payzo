using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Linking;

internal static partial class LinkLog
{
    [LoggerMessage(LogLevel.Warning, "A link to {Bank} ended with {Problem}. The bank's connection says: {Detail}")]
    public static partial void LinkFailed(this ILogger logger, string bank, BankProblem problem, string detail);

    [LoggerMessage(LogLevel.Warning, "{Bank} didn't say what is in an account: {Problem}. The bank's connection says: {Detail}")]
    public static partial void BalanceFailed(this ILogger logger, string bank, BankProblem problem, string detail);

    [LoggerMessage(LogLevel.Warning, "{Bank} couldn't be told that Payzo doesn't use its permission: {Detail}")]
    public static partial void NotGivenBack(this ILogger logger, string bank, string detail);
}
