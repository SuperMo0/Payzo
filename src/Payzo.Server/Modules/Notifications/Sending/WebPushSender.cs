using System.Net;
using Lib.Net.Http.WebPush;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Notifications.Phones;
using Polly;

namespace Payzo.Server.Modules.Notifications.Sending;

/// <summary>
/// Sends notifications as RFC 8030 says, encrypted for the phone (RFC 8291) and signed by Payzo (RFC 8292). Google or Apple, who
/// carry it, see when a phone gets something and how long it is, and can't read it.
/// </summary>
internal sealed class WebPushSender(HttpClient http, PushKeys keys, IOptions<PushSettings> settings, TimeProvider time) : IPushSender
{
    /// <summary>The name of its settings for calls to others.</summary>
    public const string ClientName = "push";

    private readonly PushServiceClient _client = new(http) { AutoRetryAfter = false }; // it would wait here, as long as they say

    public async Task<SendResult> SendAsync(ReachablePhone phone, PushNotification notification, CancellationToken cancellationToken)
    {
        // The settings can have changed since the phone gave us its address. While a release goes out, they can also be older here than on the
        // server that took it. So the phone stays: the next worker may know it.
        if (!settings.Value.IsKnown(new Uri(phone.Subscription.Endpoint)))
        {
            return new(SendOutcome.Refused, "a push service that isn't in Push:Services here");
        }

        if (keys.Find(phone.MadeFor) is not { } key)
        {
            return new(SendOutcome.Refused, "a phone with a key that isn't in Keys:Push here");
        }

        var subscription = new PushSubscription { Endpoint = phone.Subscription.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, phone.Subscription.Keys.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, phone.Subscription.Keys.Auth);
        var message = new PushMessage(notification.Json)
        {
            TimeToLive = (int)settings.Value.WaitsFor.TotalSeconds,
            Urgency = PushMessageUrgency.High, // a phone that saves its battery shows it all the same
            Topic = notification.Payment.ToString("N"), // while the phone is off, only the newest about a payment waits for it
        };
        try
        {
            await _client.RequestPushMessageDeliveryAsync(subscription, message, key, cancellationToken);
            return new(SendOutcome.Taken);
        }
        catch (PushServiceClientException refusal)
        {
            return new(OutcomeOf(refusal.StatusCode), $"{(int)refusal.StatusCode}", refusal.Headers?.RetryAfter is { } after ? after.Delta ?? (after.Date - time.GetUtcNow()) : null);
        }
        catch (Exception error) when (error is HttpRequestException or ExecutionRejectedException || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new(SendOutcome.Failed, error.GetType().Name);
        }
    }

    /// <summary>
    /// What is wrong with our key (401, 403) concerns every message, and somebody repairs it. Whatever else is wrong with a request stays wrong.
    /// </summary>
    private static SendOutcome OutcomeOf(HttpStatusCode refusal) => refusal switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.Gone => SendOutcome.Gone,
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests => SendOutcome.Failed,
        >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError => SendOutcome.Refused,
        _ => SendOutcome.Failed,
    };
}
