using BankMessages;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Balances;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Modules.Banks.Linking;
using Quartz;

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

        builder.Services.AddSingleton<SignedMessages>();
        builder.Services.AddSingleton<PublishedKeys>();
        builder.AddGateways();
        builder.Services.AddScoped<BankConnections>();
        builder.Services.AddScoped<LinkedAccounts>();
        builder.Services.AddScoped<UnusedPermissions>();
        builder.Services.AddQuartz(quartz =>
        {
            quartz.ScheduleJob<GiveBackLater>(
                trigger => trigger.StartNow().WithSimpleSchedule(schedule => schedule.WithInterval(GiveBackLater.Every).WithRepeatCount(0)),
                job => job.WithIdentity(nameof(GiveBackLater))); // its name in the log
            // A server that stops asks its jobs to stop too, and waits until each has finished what it is just doing.
            quartz.ConfigureScheduler(scheduler => scheduler.ShutdownJobInterruption = ShutdownJobInterruption.WhenWaitingForJobs);
        });
        builder.Services.AddQuartzHostedService(service => service.WaitForJobsToComplete = true);
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGetBanks();
        api.MapGetLinkedAccounts();
        api.MapStartLink();
        api.MapFinishLink();
        api.MapChangeReceivingAccount();
        api.MapRemoveAccount();
        api.MapGetBalance();
        api.MapGetBankKeys();
    }

    /// <summary>The settings can't mix test money and real money. Without any bank there is no real money either.</summary>
    private sealed class Money(IOptions<BanksSettings> settings) : IMoney
    {
        public bool IsTest { get; } = settings.Value.Gateways.All(gateway => gateway.IsTest);
    }
}
