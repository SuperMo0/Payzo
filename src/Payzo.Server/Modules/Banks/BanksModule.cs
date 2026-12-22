using BankMessages;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Balances;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Modules.Banks.Linking;
using Payzo.Server.Modules.Banks.Paying;

namespace Payzo.Server.Modules.Banks;

/// <summary>Linking bank accounts, live balances, bank connections and incoming bank messages.</summary>
internal sealed class BanksModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<BanksDbContext>(BanksDbContext.Schema);
        builder.Services.AddOptions<BanksSettings>().BindConfiguration(BanksSettings.Section, OrSayWhatIsWrong).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<BanksSettings>, BanksSettings.Validator>();
        builder.Services.AddSingleton<IBankingKeys, BankingKeysFromSettings>();
        builder.Services.AddSingleton<IMoney, Money>();

        builder.Services.AddSingleton<SignedMessages>();
        builder.Services.AddSingleton<PublishedKeys>();
        builder.AddGateways();
        builder.Services.AddScoped<BankConnections>();
        builder.Services.AddScoped<LinkedAccounts>();
        builder.Services.AddScoped<IPaymentAccounts, PaymentAccounts>();
        builder.Services.AddScoped<IBankPayments, BankPayments>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGetBanks();
        api.MapGetLinkedAccounts();
        api.MapStartLink();
        api.MapFinishLink();
        api.MapGetBalance();
        api.MapGetBankKeys();
    }

    /// <summary>
    /// By default, .NET leaves out a whole entry of a list if one value in it makes no sense, and a name that it doesn't know. So
    /// a slip in one time would quietly take a bank away, or leave the usual time in place. The server doesn't start instead.
    /// </summary>
    private static void OrSayWhatIsWrong(BinderOptions reading) => reading.ErrorOnUnknownConfiguration = false;

    /// <summary>The settings can't mix test money and real money. Without any bank there is no real money either.</summary>
    private sealed class Money(IOptions<BanksSettings> settings) : IMoney
    {
        public bool IsTest { get; } = settings.Value.Gateways.All(gateway => gateway.IsTest);
    }
}
