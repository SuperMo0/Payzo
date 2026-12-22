using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Welcome;

namespace Payzo.Server.Modules.Accounts;

/// <summary>Sign-up, sign-in, PIN, passkeys, phones and freezing.</summary>
internal sealed class AccountsModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder) =>
        builder.AddModuleDatabase<AccountsDbContext>(AccountsDbContext.Schema);

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGetWelcome();
        api.MapPlantedProblem();
    }
}
