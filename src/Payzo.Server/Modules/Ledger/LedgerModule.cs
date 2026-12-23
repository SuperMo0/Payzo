using Payzo.Server.Database;
using Payzo.Server.Modules.Ledger.Contracts;

namespace Payzo.Server.Modules.Ledger;

/// <summary>The append-only record of every payment.</summary>
internal sealed class LedgerModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<LedgerDbContext>(LedgerDbContext.Schema);
        builder.Services.AddSingleton<ILedger, Ledger>();
    }
}
