using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Contracts;
using Payzo.Server.Modules.Notifications.Phones;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Modules.Notifications.Telling;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications;

/// <summary>Tells people what happened, on the phones where they want to hear of it.</summary>
internal sealed class NotificationsModule : IModule
{
    /// <summary>For one try. The worker tries again later, so nothing is repeated here.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<NotificationsDbContext>(NotificationsDbContext.Schema);
        builder.Services.AddOptions<PushSettings>().BindConfiguration(PushSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<PushSettings>, PushSettings.Validator>();
        builder.Services.AddSingleton<NotificationsLog>();
        builder.Services.AddSingleton<PushKeys>();
        builder.Services.AddScoped<NotifiedPhones>();
        builder.Services.AddScoped<INotifiedPhones>(services => services.GetRequiredService<NotifiedPhones>());
        if (builder.IsWorker())
        {
            AddTelling(builder);
        }
    }

    /// <summary>Only the worker tells anybody anything.</summary>
    private static void AddTelling(IHostApplicationBuilder builder)
    {
        builder.Services.AddTransient<TellAboutPayments>();
        builder.Services.AddScoped<Teller>();
        builder.Services.AddOptions<OwnWebsite>().BindConfiguration(OwnWebsite.Section).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<OwnWebsite>, OwnWebsite.Validator>();
        if (builder.Configuration.GetValue<PushSender>($"{PushSettings.Section}:{nameof(PushSettings.Sender)}") == PushSender.Inbox)
        {
            builder.Services.AddSingleton<IPushSender, InboxSender>();
            return;
        }

        var push = builder.Services.AddHttpClient<IPushSender, WebPushSender>(WebPushSender.ClientName)
            .UseSocketsHttpHandler((handler, _) =>
            {
                // Only to the address that was checked, and to no other that somebody there names.
                handler.AllowAutoRedirect = false;
                handler.UseCookies = false;
                handler.AutomaticDecompression = DecompressionMethods.None;
                // Without this, .NET writes the whole address into our traces, and whoever has it knows the phone.
                handler.ActivityHeadersPropagator = null;
            });
        push.AddStandardResilienceHandler(resilience =>
            {
                resilience.Retry.ShouldHandle = _ => ValueTask.FromResult(false);
                resilience.AttemptTimeout.Timeout = Patience;
                resilience.TotalRequestTimeout.Timeout = Patience + TimeSpan.FromSeconds(1);
                resilience.CircuitBreaker.MinimumThroughput = 10;
                resilience.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);
            })
            // Each of them has its own circuit breaker, so that Apple's trouble isn't Google's.
            .SelectPipelineByAuthority();
        push.AddHttpMessageHandler(() => new WithoutBody()); // after the handler above, and so inside it: its time limit counts here too
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapChooseNotifications();
        api.MapNotifyThisPhone();
    }
}
