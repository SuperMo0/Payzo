using System.Security.Cryptography;
using DotNetCore.CAP;
using DotNetCore.CAP.Internal;
using DotNetCore.CAP.Messages;
using DotNetCore.CAP.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Operations;

namespace Payzo.Server.Events;

internal static class EventsExtensions
{
    /// <summary>
    /// Events that are saved with what they are about, and then go through Kafka to whoever wants to know. CAP does it, with a few
    /// changes that docs/adr/0011-events-and-messages.md explains.
    /// </summary>
    public static void AddEvents(this IHostApplicationBuilder builder)
    {
        var isWorker = builder.IsWorker();
        var services = builder.Services;
        builder.AddDatabase<EventsDbContext>(EventsDbContext.Schema);
        services.AddOptions<EventsSettings>().BindConfiguration(EventsSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<Outbox>();
        services.AddSingleton<EventsLog>();

        // By itself, CAP takes this number from the network card, and two copies of the server can have the same one there.
        services.AddSingleton<ISnowflakeId>(new SnowflakeId(RandomNumberGenerator.GetInt32(1024)));
        services.AddCap(cap =>
        {
            cap.UsePostgreSql(database => database.Schema = EventsDbContext.Schema);
            cap.UseKafka(kafka =>
            {
                kafka.ConnectionPoolSize = 1; // events are published one after the other
                kafka.MainConfig["log_level"] = "0"; // it writes past our log, twenty lines a second when Kafka is down
            });
            cap.EnableSubscriberParallelExecute = true; // so that one slow provider doesn't hold up all others
            cap.SubscriberParallelExecuteThreadCount = 8;
        }).AddSubscribeFilter<KeepErrorsShort>();

        services.AddOptions<PostgreSqlOptions>().Configure<IOptions<ConnectionStrings>>((database, connections) => database.ConnectionString = connections.Value.Payzo);
        services.AddOptions<KafkaOptions>().Configure<IOptions<ConnectionStrings>>((kafka, connections) => kafka.Servers = connections.Value.Kafka);
        services.AddOptions<CapOptions>().Configure<IOptions<EventsSettings>>((cap, settings) =>
        {
            var seconds = (int)settings.Value.TryAgainEvery.TotalSeconds;
            cap.FailedRetryInterval = seconds;
            cap.FallbackWindowLookbackSeconds = seconds;
            cap.FailedRetryCount = settings.Value.MostTries;
            cap.SucceedMessageExpiredAfter = (int)settings.Value.KeepFor.TotalSeconds;
            cap.FailedMessageExpiredAfter = (int)settings.Value.KeepSetAsideFor.TotalSeconds;
            cap.TopicNamePrefix = cap.GroupNamePrefix = settings.Value.Prefix;
            cap.FailedThresholdCallback = failed =>
            {
                if (failed.MessageType == MessageType.Subscribe) // what Kafka doesn't take is tried without end
                {
                    failed.ServiceProvider.GetRequiredService<EventsLog>().SetAside(failed.Message.GetName());
                }
            };
        });

        // After AddCap, which would put its own ones on top of them.
        services.Replace(ServiceDescriptor.Singleton<IStorageInitializer, TablesFromMigrations>());
        services.Replace(ServiceDescriptor.Singleton<IDataStorage, EventStorage>());
        if (isWorker)
        {
            services.AddOptions<ConnectionStrings>().Validate(connections => connections.Kafka.Length > 0, "ConnectionStrings:Kafka is missing. The worker needs it.");
            services.AddHostedService<PublishEvents>();
        }
        else
        {
            // Everything that CAP does in the background. A server only saves events, and never talks to Kafka.
            services.RemoveAll<IProcessingServer>();
        }
    }
}
