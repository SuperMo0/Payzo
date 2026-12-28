using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Modules.Payments.Limits;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Modules.Payments.QrCodes;
using Payzo.Server.Modules.Payments.Recipients;
using Payzo.Server.Modules.Payments.Repeats;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments;

/// <summary>Payment intents, payments, requests, refunds, QR codes and limits.</summary>
internal sealed class PaymentsModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<PaymentsDbContext>(PaymentsDbContext.Schema);
        builder.Services.AddSingleton(SealVersions.Now);
        builder.Services.AddSingleton<Seals>();
        builder.Services.AddSingleton<PaymentLog>();
        builder.Services.AddScoped<IPaymentNews, PaymentNewsReader>();
        if (builder.IsWorker())
        {
            return; // it reads what became of a payment, and pays nothing
        }

        builder.Services.AddOptions<PaymentsSettings>().BindConfiguration(PaymentsSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddScoped<Turns>();
        builder.Services.AddScoped<QrCodeStore>();
        builder.Services.AddScoped<RecipientSearch>();
        builder.Services.AddScoped<SendingLimits>();
        builder.Services.AddScoped<IntentStore>();
        builder.Services.AddScoped<PaymentStore>();
        builder.Services.AddScoped<Records>();
        builder.Services.AddScoped<IPaymentsUnderway, PaymentsUnderway>();
        builder.Services.AddScoped<IToldPayments, ToldPayments>();

        builder.Services.AddSingleton<PaymentSignal>();
        builder.Services.AddSingleton<BankPlaces>();
        builder.Services.AddScoped<PaymentCarrier>();
        builder.Services.AddHostedService<CarryPayments>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.ServiceProvider.GetRequiredService<PaymentLog>().LimitsAre(api.ServiceProvider.GetRequiredService<IOptions<PaymentsSettings>>().Value);
        api.MapGetMyQrCode();
        api.MapScanCode();
        api.MapFindRecipient();
        api.MapPeoplePaid();
        api.MapGetSendingLimit();
        api.MapMakeIntent();
        api.MapGetIntent();
        api.MapPay();
        api.MapGetPayments();
        api.MapGetArrivals();
    }
}
