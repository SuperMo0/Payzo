using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Payzo.Server.Modules.Notifications.Wording;

namespace Payzo.Server.Modules.Notifications.Sending;

/// <summary>
/// What a browser gets, in the form of the W3C's
/// <see href="https://www.w3.org/TR/push-api/#declarative-push-message">declarative push message</see>. Safari shows it by itself, if
/// <c>navigate</c> is a whole address: it reads that without knowing which page it belongs to. In other browsers the app's service worker
/// reads the same fields and shows it (<c>service-worker/messages.ts</c>). The address is always the page of a payment: the app opens no other.
/// </summary>
internal static class PushContent
{
    private static readonly JsonSerializerOptions Format = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // it is encrypted JSON and never part of a page, and Arabic letters would take six characters each
    };

    /// <param name="payment">Where a tap leads.</param>
    /// <param name="part">
    /// If it is about a part of the payment that went back after the end. Each of these is news that stays true, so none takes the place of another.
    /// </param>
    public static string Write(NotificationText text, Words words, Guid payment, Uri website, Guid? part = null) => JsonSerializer.Serialize(
        // A tag lets a newer notification take the place of an older one about the same thing.
        new Message(8030, new(
            text.Title, text.Body, words.Language, words.Direction, part is null ? $"payment-{payment}" : $"back-{part}", new Uri(website, $"/activity/{payment}").AbsoluteUri)),
        Format);

    /// <param name="WebPush">Always 8030, for RFC 8030: it says that this is such a message.</param>
    private sealed record Message([property: JsonPropertyName("web_push")] int WebPush, [property: JsonPropertyName("notification")] Notification Notification);

    private sealed record Notification(
        [property: JsonPropertyName("title")] string Title, [property: JsonPropertyName("body")] string Body, [property: JsonPropertyName("lang")] string Lang,
        [property: JsonPropertyName("dir")] string Dir, [property: JsonPropertyName("tag")] string Tag, [property: JsonPropertyName("navigate")] string Navigate);
}
