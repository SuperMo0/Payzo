using Microsoft.EntityFrameworkCore.Infrastructure;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Linking;

namespace Payzo.Server.Modules.Banks.Paying;

internal sealed class PaymentAccounts(LinkedAccounts accounts, BankConnections banks, IServiceScopeFactory scopes) : IPaymentAccounts
{
    public async Task<bool> HasAnyAsync(CancellationToken cancellationToken) => await accounts.AllAsync(cancellationToken) is not [];

    public async Task<PaymentAccount?> FindOwnAsync(Guid id, CancellationToken cancellationToken) =>
        Of((await accounts.AllAsync(cancellationToken)).SingleOrDefault(account => account.Id == id));

    public async Task<PaymentAccount?> FindReceivingAsync(Guid customer, CancellationToken cancellationToken)
    {
        await using var theirs = scopes.CreateScopeFor(customer);
        return OnlyIfFit((await theirs.ServiceProvider.GetRequiredService<LinkedAccounts>().AllAsync(cancellationToken)).SingleOrDefault(account => account.Receives));
    }

    public async Task<PaymentAccount?> FindReceivingAsync(DatabaseFacade transaction, Guid customer, CancellationToken cancellationToken) =>
        OnlyIfFit(await accounts.FindReceivingAsync(transaction, customer, cancellationToken));

    public string NameOf(string bank) => banks.Find(bank)?.Bank.Name ?? bank;

    private PaymentAccount? OnlyIfFit(UsableAccount? account) => account is not null && banks.Find(account.Bank.Id)?.Connection.IsFitForPayments is true ? Of(account) : null;

    /// <summary>A linked account always has its name from its bank.</summary>
    private static PaymentAccount? Of(UsableAccount? account) =>
        account is null ? null : new(account.Id, account.Bank.Id, account.Number, account.Name) { NameIsChecked = true };
}
