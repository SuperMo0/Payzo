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
        // The oldest, until people can choose (#33).
        return await theirs.ServiceProvider.GetRequiredService<LinkedAccounts>().AllAsync(cancellationToken) is [var oldest, ..] ? Of(oldest) : null;
    }

    public string NameOf(string bank) => banks.Find(bank)?.Bank.Name ?? bank;

    private static PaymentAccount? Of(UsableAccount? account) => account is null ? null : new(account.Id, account.Bank.Id, account.Number);
}
