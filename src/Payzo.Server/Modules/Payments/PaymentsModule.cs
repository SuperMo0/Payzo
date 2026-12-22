using Payzo.Server.Modules.Payments.Recipients;

namespace Payzo.Server.Modules.Payments;

/// <summary>Payment intents, payments, requests, refunds, QR codes and limits.</summary>
internal sealed class PaymentsModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<PaymentsSettings>().BindConfiguration(PaymentsSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddScoped<RecipientSearch>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api) => api.MapFindRecipient();
}
