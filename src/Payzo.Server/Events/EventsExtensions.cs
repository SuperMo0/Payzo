using System.Security.Cryptography;
using Confluent.Kafka;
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
    /// <summary>CAP's own class for this isn't public.</summary>
    public static bool StartsCap(ServiceDescriptor service) =>
        service.ServiceType == typeof(IHostedService) && service.ImplementationFactory?.Method.Module.Assembly == typeof(CapOptions).Assembly;

    /// <summary>
    /// Events that are saved with what they are about, and then go through Kafka to whoever wants to know. CAP does it, with a few
    /// changes that docs/adr/0011-events-and-messages.md explains.
    /// </summary>
    public static void AddEvents(this IHostApplicationBuilder builder)
    {
        var isWorker = builder.IsWorker();
        var services = builder.Services;
        // It says at every try that it can't reach Kafka. EventsLog says that once. Everything else that goes wrong there still counts.
        builder.Logging.AddFilter("DotNetCore.CAP.Internal.ConsumerRegister", level => level is >= LogLevel.Warning and not LogLevel.Critical);
        // An error for every event that somebody still has to be told about, once a minute. Whoever tells them has said why, and
        // payzo.events.untold says how many there are.
        builder.Logging.AddFilter("DotNetCore.CAP.Internal.SubscribeExecutor", LogLevel.None);
        // Two lines for each event.
        builder.Logging.AddFilter("DotNetCore.CAP", LogLevel.Warning);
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
                // It writes past our log, many lines a second when Kafka is down. EventsLog says it once.
                kafka.MainConfig["log_level"] = "0";
                kafka.MainConfig["reconnect.backoff.ms"] = "1000";
                // CAP doesn't say goodbye to Kafka when it stops. For so long, Kafka then gives nothing to the next worker.
                kafka.MainConfig["session.timeout.ms"] = "10000";
                // It would be a minute, and until then nobody hears that Kafka is back.
                kafka.MainConfig["socket.timeout.ms"] = "10000";
                // After any other error CAP stops listening for good, and only a line in the log says so. All of them pass, except for a fatal one.
                // This comes from reading CAP's code: docs/adr/0011-events-and-messages.md says what we tried.
                kafka.RetriableErrorCodes = [.. Enum.GetValues<ErrorCode>().Where(code => code != ErrorCode.Local_Fatal)];
            });
            // So that one slow provider doesn't hold up all others, the first time. What has to be tried again goes one after the other, in a
            // round that starts anew each TryAgainEvery, also if the one before isn't over. At most four of these hands ever hold an email
            // (EmailSender), so eight are left for phones.
            cap.EnableSubscriberParallelExecute = true;
            cap.SubscriberParallelExecuteThreadCount = 12;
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
            // Everything that CAP does in the background, and what starts and stops it. A server only saves events, and never talks to Kafka.
            services.RemoveAll<IProcessingServer>();
            services.Remove(services.Single(StartsCap));
        }
    }
}
