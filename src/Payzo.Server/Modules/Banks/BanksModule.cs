using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Modules.Banks.Linking;

namespace Payzo.Server.Modules.Banks;

/// <summary>Linking bank accounts, live balances, bank connections and incoming bank messages.</summary>
internal sealed class BanksModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<BanksDbContext>(BanksDbContext.Schema);
        builder.Services.AddOptions<BanksSettings>().BindConfiguration(BanksSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<BanksSettings>, BanksSettings.Validator>();
        builder.Services.AddSingleton<IBankingKeys, BankingKeysFromSettings>();
        builder.Services.AddSingleton<IMoney, Money>();

        builder.AddGateways();
        builder.Services.AddSingleton<BankConnections>();
        builder.Services.AddScoped<LinkedAccounts>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGetBanks();
        api.MapGetLinkedAccounts();
        api.MapStartLink();
        api.MapFinishLink();
    }

    /// <summary>The settings can't mix test money and real money. Without any bank there is no real money either.</summary>
    private sealed class Money(IOptions<BanksSettings> settings) : IMoney
    {
        public bool IsTest { get; } = settings.Value.Gateways.All(gateway => gateway.IsTest);
    }
}
