using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Linking;

namespace Payzo.Server.Modules.Banks.Paying;

internal sealed partial class BankPayments(
    BankConnections banks, LinkedAccounts accounts, IOptions<BanksSettings> settings, ILogger<BankPayments> logger) : IBankPayments
{
    /// <summary>For a bank that isn't in the settings any more. Its payments are still ours.</summary>
    private static readonly PaymentTimes Usual = new();

    public PaymentTimes TimesOf(string bank) => banks.Find(bank)?.Connection.Times ?? Usual;

    public bool CanSayWhatArrived(string bank) => banks.Find(bank)?.Bank.Abilities.Contains(BankAbility.InstantAnswer) is true;

    public async Task<bool> SendAsync(PaymentOrder payment, Guid account, CancellationToken cancellationToken)
    {
        var from = (await accounts.AllAsync(cancellationToken)).SingleOrDefault(one => one.Id == account);
        if (from is null || from.Bank.Id != payment.From.Bank || from.Number != payment.From.Number)
        {
            NotSent(payment.Id, payment.From.Bank, "The person has removed the account."); // so nobody has a permission for it
            return false;
        }

        return await TryAsync(
            payment, payment.From.Bank, async (connection, patience) =>
            {
                await connection.SendPaymentAsync(payment, from.Access, patience);
                return true;
            },
            cancellationToken) is { Result: true };
    }

    public async Task<BankReply> AskAsync(PaymentOrder payment, PaymentSide side, CancellationToken cancellationToken)
    {
        var (answer, problem) = await TryAsync(
            payment, side == PaymentSide.Payer ? payment.From.Bank : payment.To.Bank,
            (connection, patience) => connection.AskPaymentAsync(payment, side, patience), cancellationToken);
        return new(answer, DoesNotFit: problem == BankProblem.DoesNotFit);
    }

    /// <summary>Calls a bank within its time. Only the caller's own wish to stop gets through.</summary>
    private async Task<(T? Result, BankProblem? Problem)> TryAsync<T>(
        PaymentOrder payment, string bank, Func<IBankConnection, CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        if (banks.Find(bank) is not { Connection: var connection })
        {
            NoClearAnswer(payment.Id, bank, BankProblem.NoAnswer, "It isn't in the settings any more.");
            return (default, BankProblem.NoAnswer);
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(settings.Value.Patience);
        try
        {
            return (await call(connection, patience.Token), null);
        }
        catch (BankConnectionException error)
        {
            NoClearAnswer(payment.Id, bank, error.Problem, error.Message);
            return (default, error.Problem);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            NoClearAnswer(payment.Id, bank, BankProblem.NoAnswer, "It took too long.");
            return (default, BankProblem.NoAnswer);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Payment {PaymentId} wasn't sent to {Bank}: {Detail}")]
    private partial void NotSent(Guid paymentId, string bank, string detail);

    [LoggerMessage(LogLevel.Warning, "{Bank} gave no clear answer about payment {PaymentId}: {Problem}. {Detail}")]
    private partial void NoClearAnswer(Guid paymentId, string bank, BankProblem problem, string detail);
}
