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

    public IEnumerable<string> All => banks.Banks.Select(bank => bank.Id);

    public PaymentTimes TimesOf(string bank) => banks.Find(bank)?.Connection.Times ?? Usual;

    public bool IsFitForPayments(string bank) => banks.Find(bank)?.Connection.IsFitForPayments is true;

    public bool CanSayWhatArrived(string bank) => banks.Find(bank)?.Bank.Abilities.Contains(BankAbility.InstantAnswer) is true;

    public async Task<SendOutcome> SendAsync(PaymentOrder payment, Guid account, Func<CancellationToken, Task<bool>> goesOut, CancellationToken cancellationToken)
    {
        // Nobody can prepare such a payment. But this is the last look before money moves, and the settings can have changed since. It has to be
        // both banks: where the money arrives, a rule that is missing makes it just as unsafe.
        foreach (var bank in (string[])[payment.From.Bank, payment.To.Bank])
        {
            if (!IsFitForPayments(bank))
            {
                NotSent(payment.Id, payment.From.Bank, $"The connection of {bank} hasn't shown all rules for payments.");
                return SendOutcome.NotFit;
            }
        }

        var from = (await accounts.AllAsync(cancellationToken)).SingleOrDefault(one => one.Id == account);
        if (from is null || from.Bank.Id != payment.From.Bank || from.Number != payment.From.Number)
        {
            NotSent(payment.Id, payment.From.Bank, "The person has removed the account."); // so nobody has a permission for it
            return SendOutcome.NoPermission;
        }

        var (isTaken, problem) = await TryAsync(
            payment, payment.From.Bank, async (connection, patience) => (bool?)await connection.SendPaymentAsync(payment, from.Access, goesOut, patience), cancellationToken);
        return (isTaken, problem) switch
        {
            (true, _) => SendOutcome.Taken,
            (false, _) => SendOutcome.HeldBack,
            (_, { Problem: BankProblem.LinkEnded }) => SendOutcome.NoPermission,
            (_, { SaysForbidden: true }) => SendOutcome.Forbidden,
            (_, { Problem: BankProblem.DoesNotFit }) => SendOutcome.DoesNotFit,
            _ => SendOutcome.Unclear,
        };
    }

    public async Task<BankReply> AskAsync(PaymentOrder payment, PaymentSide side, CancellationToken cancellationToken)
    {
        var (reply, problem) = await TryAsync(
            payment, side == PaymentSide.Payer ? payment.From.Bank : payment.To.Bank,
            (connection, patience) => connection.AskPaymentAsync(payment, side, patience), cancellationToken);
        return problem is null ? reply : new(Answer: null, DoesNotFit: problem.Problem == BankProblem.DoesNotFit);
    }

    /// <summary>Calls a bank within its time. Only the caller's own wish to stop gets through.</summary>
    private async Task<(T? Result, BankConnectionException? Problem)> TryAsync<T>(
        PaymentOrder payment, string bank, Func<IBankConnection, CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        if (banks.Find(bank) is not { Connection: var connection })
        {
            return Unclear(new(BankProblem.NoAnswer, "It isn't in the settings any more."));
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(settings.Value.Patience);
        try
        {
            return (await call(connection, patience.Token), null);
        }
        catch (BankConnectionException error)
        {
            return Unclear(error);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unclear(new(BankProblem.NoAnswer, "It took too long."));
        }

        (T?, BankConnectionException?) Unclear(BankConnectionException problem)
        {
            NoClearAnswer(payment.Id, bank, problem.Message);
            return (default, problem);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Payment {PaymentId} wasn't sent to {Bank}: {Detail}")]
    private partial void NotSent(Guid paymentId, string bank, string detail);

    [LoggerMessage(LogLevel.Warning, "{Bank} gave no clear answer about payment {PaymentId}. {Detail}")]
    private partial void NoClearAnswer(Guid paymentId, string bank, string detail);
}
