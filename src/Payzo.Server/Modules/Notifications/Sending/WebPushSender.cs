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

    public async Task<PushResult> SendAsync(ReachablePhone phone, PushNotification notification, CancellationToken cancellationToken)
    {
        // The list can have become shorter since the phone gave us its address.
        if (!settings.Value.IsKnown(new Uri(phone.Subscription.Endpoint)))
        {
            return new(PushOutcome.Gone);
        }

        if (keys.Find(phone.MadeFor) is not { } key)
        {
            return new(PushOutcome.Gone); // the app switches notifications on again with the new key, the next time it opens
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
            return new(PushOutcome.Taken);
        }
        catch (PushServiceClientException refusal)
        {
            return refusal.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone
                ? new(PushOutcome.Gone)
                : new(PushOutcome.Failed, $"{(int)refusal.StatusCode}", refusal.Headers?.RetryAfter is { } after ? after.Delta ?? (after.Date - time.GetUtcNow()) : null);
        }
        catch (Exception error) when (error is HttpRequestException or ExecutionRejectedException || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new(PushOutcome.Failed, error.GetType().Name);
        }
    }
}
