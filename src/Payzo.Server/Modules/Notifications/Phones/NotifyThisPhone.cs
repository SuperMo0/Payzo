using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Phones;

/// <param name="PushKey">The one from <c>GET /notifications</c> with which the browser switched them on (its <c>options.applicationServerKey</c>).</param>
/// <param name="Subscription">What the browser's <c>PushSubscription.toJSON()</c> gave.</param>
internal sealed record NotifyThisPhoneRequest([property: Required, MaxLength(100)] string PushKey, [property: JsonRequired] Subscription Subscription);

internal static class NotifyThisPhone
{
    /// <summary>What the operator reads about unknown services from one person.</summary>
    private const int MostToldAnHour = 3;

    /// <summary>Of a computer, in letters (RFC 1035).</summary>
    private const int LongestName = 253;

    public static void MapNotifyThisPhone(this IEndpointRouteBuilder api)
    {
        api.MapPut("/notifications/phone", async (
                NotifyThisPhoneRequest request, ICurrentPhone phone, NotifiedPhones phones, PushKeys keys, IOptions<PushSettings> settings, CurrentCustomer customer, RateLimits limits,
                NotificationsLog log, CancellationToken cancellationToken) =>
            {
                if (!Uri.TryCreate(request.Subscription.Endpoint, UriKind.Absolute, out var address) || !settings.Value.IsKnown(address))
                {
                    // Anybody can write anything there, so nobody fills the log with it.
                    if ((await limits.TakeAsync($"unknown-push-service:{customer.Id}", MostToldAnHour, TimeSpan.FromHours(1))).IsAllowed)
                    {
                        log.UnknownService(address?.IdnHost is { Length: <= LongestName } name ? name : null);
                    }

                    return NotificationProblems.UnknownService;
                }

                if (keys.Find(request.PushKey) is null)
                {
                    return NotificationProblems.KeyChanged;
                }

                await phones.AddAsync(phone.Id, request.Subscription, request.PushKey, RequestLanguage.Current, cancellationToken);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("notifyThisPhone")
            .WithTags("Notifications")
            .WithSummary("Switches notifications on for this phone. While they are on here (isOnHere), the app sends this again at every start, because a browser can change where they go. Never otherwise: somebody may have switched them off.");

        api.MapDelete("/notifications/phone", async (ICurrentPhone phone, NotifiedPhones phones, CancellationToken cancellationToken) =>
            {
                await phones.ForgetAsync(phone.Id, cancellationToken);
                return TypedResults.NoContent();
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("stopNotifyingThisPhone")
            .WithTags("Notifications")
            .WithSummary("Switches notifications off for this phone. The app also ends the browser's own subscription, here and when somebody signs out.");
    }
}
