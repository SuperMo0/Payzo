using System.Net;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Contracts;
using Payzo.Server.Modules.Notifications.Emails;
using Payzo.Server.Modules.Notifications.Phones;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Modules.Notifications.Telling;
using Payzo.Server.Operations;
using Quartz;

namespace Payzo.Server.Modules.Notifications;

/// <summary>Tells people what happened, on the phones where they want to hear of it, and by email if they have added an address.</summary>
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
        builder.Services.AddOptions<EmailSettings>().BindConfiguration(EmailSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<EmailSecrets>();
        builder.Services.AddScoped<EmailAddresses>();
        if (builder.IsWorker())
        {
            AddTelling(builder);
        }
    }

    /// <summary>Only the worker tells anybody anything.</summary>
    private static void AddTelling(IHostApplicationBuilder builder)
    {
        builder.Services.AddTransient<TellAboutPayments>();
        builder.Services.AddTransient<SendEmailCodes>();
        builder.Services.AddScoped<Messages>();
        builder.Services.AddScoped<Teller>();
        builder.Services.AddScoped<Receipts>();
        builder.Services.AddScoped<EmailCodes>();
        AddEmails(builder);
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

    /// <summary>Only the worker knows who sends our emails, and the password for that.</summary>
    private static void AddEmails(IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<EmailServer>().BindConfiguration(EmailServer.Section).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<EmailServer>, EmailServer.Validator>();
        builder.Services.AddSingleton<Func<ISmtpClient>>(() => new SmtpClient());
        builder.Services.AddSingleton<EmailSender>();
        builder.Services.AddSingleton(EmailWriter.Encoder); // the worker writes no other HTML, and a server doesn't get this one
        builder.Services.AddSingleton<EmailWriter>();
        builder.Services.AddSingleton<EmailQuota>();
        builder.Services.AddQuartz(quartz => quartz.ScheduleJob<ForgetNewEmails>(
            trigger => trigger.StartNow().WithSimpleSchedule(schedule => schedule.WithInterval(ForgetNewEmails.Every).RepeatForever()),
            job => job.WithIdentity(nameof(ForgetNewEmails)))); // its name in the log
        builder.Services.AddQuartzHostedService(service => service.WaitForJobsToComplete = true);
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapChooseNotifications();
        api.MapNotifyThisPhone();
        api.MapAddEmail();
        api.MapChangeEmail();
    }
}
