using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Phones;

/// <param name="PublicKey">The <c>pushKey</c> from <c>GET /notifications</c> with which the browser switched them on (its <c>options.applicationServerKey</c>).</param>
/// <param name="Subscription">What the browser's <c>PushSubscription.toJSON()</c> gave.</param>
internal sealed record NotifyThisPhoneRequest([property: Required, MaxLength(100)] string PublicKey, [property: JsonRequired] Subscription Subscription);

internal static class NotifyThisPhone
{
    public static void MapNotifyThisPhone(this IEndpointRouteBuilder api)
    {
        api.MapPut("/notifications/phone", async (
                NotifyThisPhoneRequest request, ICurrentPhone phone, NotifiedPhones phones, PushKeys keys, IOptions<PushSettings> settings, NotificationsLog log,
                CancellationToken cancellationToken) =>
            {
                if (!Uri.TryCreate(request.Subscription.Endpoint, UriKind.Absolute, out var address) || !settings.Value.IsKnown(address))
                {
                    log.UnknownService(address?.IdnHost);
                    return NotificationProblems.UnknownService;
                }

                if (keys.Find(request.PublicKey) is null)
                {
                    return NotificationProblems.KeyChanged;
                }

                await phones.AddAsync(phone.Id, request.Subscription, request.PublicKey, RequestLanguage.Current, cancellationToken);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("notifyThisPhone")
            .WithTags("Notifications")
            .WithSummary("Switches notifications on for this phone. The app sends this again at every start, because a browser can change where they go.");

        api.MapDelete("/notifications/phone", async (ICurrentPhone phone, NotifiedPhones phones, CancellationToken cancellationToken) =>
            {
                await phones.ForgetAsync(phone.Id, cancellationToken);
                return TypedResults.NoContent();
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("stopNotifyingThisPhone")
            .WithTags("Notifications")
            .WithSummary("Switches notifications off for this phone.");
    }
}
