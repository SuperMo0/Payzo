using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Payzo.Server.Modules.Notifications.Phones;

namespace Payzo.Server.Modules.Notifications.Sending;

/// <summary>
/// Stands in for Google, Apple and the others on a developer's own computer, and in the browser tests: it puts each notification into
/// the inbox there (Mailpit), as an email to the phone. The server doesn't start with it anywhere else (<see cref="PushSettings"/>).
/// </summary>
internal sealed class InboxSender(IOptions<PushSettings> settings) : IPushSender
{
    private const int Patience = 5000;

    public async Task<SendResult> SendAsync(ReachablePhone phone, PushNotification notification, CancellationToken cancellationToken)
    {
        var said = System.Text.Json.JsonElement.Parse(notification.Json).GetProperty("notification");
        using var email = new MimeMessage();
        email.From.Add(new MailboxAddress("Payzo", "notifications@payzo.local"));
        email.To.Add(new MailboxAddress("A phone", $"{phone.Id}@phone.local"));
        email.Subject = said.GetProperty("title").GetString()!;
        email.Body = new TextPart("plain") { Text = $"{said.GetProperty("body")}\n\n{notification.Json}\n" };
        try
        {
            using var smtp = new SmtpClient { Timeout = Patience };
            await smtp.ConnectAsync(settings.Value.Inbox!.Host, settings.Value.Inbox.Port, SecureSocketOptions.None, cancellationToken);
            await smtp.SendAsync(email, cancellationToken);
            await smtp.DisconnectAsync(quit: true, cancellationToken);
            return new(SendOutcome.Taken);
        }
        catch (Exception error) when (error is IOException or System.Net.Sockets.SocketException or CommandException or ProtocolException or TimeoutException)
        {
            return new(SendOutcome.Failed, error.GetType().Name);
        }
    }
}
