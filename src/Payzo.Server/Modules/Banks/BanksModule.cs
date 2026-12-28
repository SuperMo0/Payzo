using BankMessages;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Balances;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Keeping;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Modules.Banks.Linking;
using Payzo.Server.Modules.Banks.Messages;
using Payzo.Server.Modules.Banks.Paying;
using Payzo.Server.Operations;
using Quartz;

namespace Payzo.Server.Modules.Banks;

/// <summary>Linking bank accounts, live balances, bank connections and incoming bank messages.</summary>
internal sealed partial class BanksModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<BanksDbContext>(BanksDbContext.Schema);
        builder.Services.AddOptions<BanksSettings>().BindConfiguration(BanksSettings.Section, OrSayWhatIsWrong).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<BanksSettings>, BanksSettings.Validator>();
        builder.Services.AddSingleton<IMoney, Money>();
        if (builder.IsWorker())
        {
            return; // it only asks whether the money is real, and has none of the keys for banks
        }

        builder.Services.AddSingleton<IBankingKeys, BankingKeysFromSettings>();
        builder.Services.AddSingleton<SignedMessages>();
        builder.Services.AddSingleton<PublishedKeys>();
        builder.Services.AddKeyedSingleton(GatewayConnection.AtTheDoor, (provider, _) => new PublishedKeys(provider.GetRequiredService<TimeProvider>(), isForAnybody: true));
        builder.Services.AddSingleton<SeenKeys>();
        builder.Services.AddSingleton<BankMessageLog>();
        builder.AddGateways();
        builder.Services.AddScoped<KeptMessages>();
        builder.Services.AddScoped<BankConnections>();
        builder.Services.AddScoped<LinkedAccounts>();
        builder.Services.AddScoped<IPaymentAccounts, PaymentAccounts>();
        builder.Services.AddScoped<IBankPayments, BankPayments>();
        builder.Services.AddScoped<UnusedPermissions>();
        builder.Services.AddQuartz(quartz =>
        {
            quartz.ScheduleJob<GiveBackLater>(
                trigger => trigger.StartNow().WithSimpleSchedule(schedule => schedule.WithInterval(GiveBackLater.Every).RepeatForever()),
                job => job.WithIdentity(nameof(GiveBackLater))); // its name in the log
            // A server that stops asks its jobs to stop too, and waits until each has finished what it is just doing.
            quartz.ConfigureScheduler(scheduler => scheduler.ShutdownJobInterruption = ShutdownJobInterruption.WhenWaitingForJobs);
        });
        builder.Services.AddQuartzHostedService(service => service.WaitForJobsToComplete = true);
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        SayWhoCanPay(api.ServiceProvider.GetRequiredService<IOptions<BanksSettings>>().Value, api.ServiceProvider.GetRequiredService<ILogger<BanksModule>>());
        MessagesAreKept(api.ServiceProvider.GetRequiredService<ILogger<BanksModule>>(), api.ServiceProvider.GetRequiredService<IBankingKeys>().Archive.KeyId);
        api.MapGetBanks();
        api.MapGetLinkedAccounts();
        api.MapStartLink();
        api.MapFinishLink();
        api.MapChangeReceivingAccount();
        api.MapRemoveAccount();
        api.MapGetBalance();
        api.MapGetBankKeys();
        api.MapTakeBankMessage();
    }

    /// <summary>
    /// By default, .NET leaves out a whole entry of a list if one value in it makes no sense, and a name that it doesn't know. So
    /// a slip in one time would quietly take a bank away, or leave the usual time in place. The server doesn't start instead.
    /// </summary>
    private static void OrSayWhatIsWrong(BinderOptions reading) => reading.ErrorOnUnknownConfiguration = true;

    /// <summary>
    /// Said once for each connection, when the server starts. Whoever has just stopped a bank sees here whether it has worked, and which place
    /// in the settings it is.
    /// </summary>
    private static void SayWhoCanPay(BanksSettings settings, ILogger logger)
    {
        foreach (var (place, gateway) in settings.Gateways.Index())
        {
            var (setting, banks) = ($"{BanksSettings.Section}:{nameof(BanksSettings.Gateways)}:{place}", string.Join(", ", gateway.Banks.Select(bank => bank.Id)));
            if (gateway.KeepsRules.Missing() is [_, ..] missing)
            {
                NoPayments(logger, gateway.Id, setting, banks, string.Join(", ", missing));
            }
            else
            {
                Payments(logger, gateway.Id, setting, banks);
            }
        }
    }

    [LoggerMessage(LogLevel.Information, "Payments can start and end at the banks behind {Connection} ({Setting}): {Banks}.", EventName = "BanksWithPayments")]
    private static partial void Payments(ILogger logger, string connection, string setting, string banks);

    [LoggerMessage(LogLevel.Warning, "No payment starts or ends at the banks behind {Connection} ({Setting}): {Banks}. It hasn't shown {MissingRules}.", EventName = "BanksWithoutPayments")]
    private static partial void NoPayments(ILogger logger, string connection, string setting, string banks, string missingRules);

    /// <summary>
    /// Said when the server starts. With another certificate than its owner thinks, nobody would notice that every message from then on is lost.
    /// </summary>
    [LoggerMessage(LogLevel.Information, "Messages between Payzo and banks about payments are kept for the private key with the fingerprint {ArchiveKey}.", EventName = "BankArchiveKey")]
    private static partial void MessagesAreKept(ILogger logger, string archiveKey);

    /// <summary>The settings can't mix test money and real money. Without any bank there is no real money either.</summary>
    private sealed class Money(IOptions<BanksSettings> settings) : IMoney
    {
        public bool IsTest { get; } = settings.Value.Gateways.All(gateway => gateway.IsTest);
    }
}
