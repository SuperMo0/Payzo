using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Payzo.Server.Modules.Notifications.Sending;
using Polly;
using Polly.CircuitBreaker;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// Hands an email to whoever sends ours, over SMTP (RFC 5321). Whatever goes wrong there is an answer and no exception, and never has the text
/// of theirs in it: "no such mailbox" usually comes with the address.
/// </summary>
/// <remarks>
/// Only what the provider says about the mailbox itself counts against an address. If our own account there has trouble, it says no to
/// everybody, and then nobody must have to confirm their address again.
/// </remarks>
internal sealed partial class EmailSender : IDisposable
{
    /// <summary>For everything until they have all of the email, also for an answer that comes letter by letter.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>
    /// From then on. Whoever gives up here sends the email a second time, which is why RFC 5321 allows ten minutes (4.5.3.2.6). But both together have
    /// to be less than a message is in one hand (<c>Messages</c>).
    /// </summary>
    private static readonly TimeSpan PatienceForLastAnswer = TimeSpan.FromSeconds(30);

    /// <summary>Of the worker's hands, so that the others are always free for phones (<c>EventsExtensions</c>).</summary>
    private const int MostAtOnce = 4;

    /// <summary>
    /// What a mail server says about an email is less than a tenth of this, certificates included. MailKit keeps an answer until its end, and one
    /// without an end filled 500 MB in three seconds when we tried it.
    /// </summary>
    private const int MostRead = 64 * 1024;

    private readonly EmailServer _server;
    private readonly Func<ISmtpClient> _newClient;
    private readonly TimeProvider _time;
    private readonly ConcurrencyLimiter _hands = new(new() { PermitLimit = MostAtOnce });
    private readonly ResiliencePipeline<Try> _pipeline;

    /// <param name="server">Where it is, and how we sign in there.</param>
    /// <param name="newClient">MailKit's own, with a new connection for each email.</param>
    /// <param name="time">Says when it has taken too long.</param>
    public EmailSender(IOptions<EmailServer> server, Func<ISmtpClient> newClient, TimeProvider time)
    {
        (_server, _newClient, _time) = (server.Value, newClient, time);
        // Not from the services: those pipelines log each exception with its text.
        _pipeline = new ResiliencePipelineBuilder<Try> { TimeProvider = time }
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions<Try>
            {
                // Once half of the last tries have failed, the others needn't find that out one by one.
                FailureRatio = 0.5,
                MinimumThroughput = 3,
                SamplingDuration = TimeSpan.FromMinutes(2),
                BreakDuration = TimeSpan.FromMinutes(1),
                ShouldHandle = tried => ValueTask.FromResult(tried.Outcome is { Result.ConcernsAll: true }),
            })
            .Build();
    }

    /// <summary>One of the few places. Whoever gets none comes back later, without waiting for one. Dispose it after sending.</summary>
    public IDisposable? TakePlace()
    {
        var place = _hands.AttemptAcquire();
        if (place.IsAcquired)
        {
            return place;
        }

        place.Dispose();
        return null;
    }

    public async Task<TryResult> SendAsync(MimeMessage email, CancellationToken cancellationToken)
    {
        try
        {
            return (await _pipeline.ExecuteAsync(async stop => await TryAsync(email, stop), cancellationToken)).Result;
        }
        catch (BrokenCircuitException error) // nobody asks them just now
        {
            return new(TryOutcome.Failed, error.GetType().Name);
        }
    }

    private async Task<Try> TryAsync(MimeMessage email, CancellationToken cancellationToken)
    {
        // Not Polly's time limit: that one can't get longer on the way.
        using var patience = new CancellationTokenSource(Patience, _time);
        using var stops = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, patience.Token);
        var handingOver = new HandingOver(whenDone: () => patience.CancelAfter(PatienceForLastAnswer));
        try
        {
            using var smtp = _newClient();
            smtp.LocalDomain = EmailAddress.DomainOf(_server.From); // otherwise it would tell everybody our address inside the network
            using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(_server.Address!.IdnHost, _server.Port, stops.Token);
            await using var connection = new ReadsAtMost(new NetworkStream(socket), MostRead);
            await smtp.ConnectAsync(
                connection, _server.Address.IdnHost, _server.Port,
                _server.IsDeveloperInbox ? SecureSocketOptions.None : _server.EncryptsFromTheStart ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls,
                stops.Token);
            if (!_server.IsDeveloperInbox)
            {
                await smtp.AuthenticateAsync(_server.User, _server.Password, stops.Token);
            }

            await smtp.SendAsync(email, stops.Token, handingOver);
            await SayGoodbyeAsync(smtp, stops.Token);
            return new(new(TryOutcome.Taken));
        }
        catch (Exception error) when (error is not OperationCanceledException || patience.IsCancellationRequested) // of any kind: all of them can have an address in their text
        {
            return Of(error, handingOver.IsDone);
        }
    }

    /// <summary>They have the email. Whatever happens now, it must not go out a second time.</summary>
    private static async Task SayGoodbyeAsync(ISmtpClient smtp, CancellationToken cancellationToken)
    {
        try
        {
            await smtp.DisconnectAsync(quit: true, cancellationToken);
        }
        catch (Exception)
        {
            // nothing depends on it
        }
    }

    /// <param name="error">What went wrong.</param>
    /// <param name="haveAll">Whether they have all of the email. Then only an answer of theirs says that they don't take it.</param>
    private static Try Of(Exception error, bool haveAll)
    {
        if (error is not SmtpCommandException refusal)
        {
            // No connection, no encryption, they don't let us in, or say nothing.
            return new(new(haveAll ? TryOutcome.Unanswered : TryOutcome.Failed, error is OperationCanceledException ? nameof(TimeoutException) : error.GetType().Name), ConcernsAll: true);
        }

        // Only the numbers of what they said (RFC 3463).
        var details = AtTheStart.Match(refusal.ResponseText ?? "").Value;
        var why = $"{(int)refusal.StatusCode} {details} {refusal.ErrorCode}".Replace("  ", " ", StringComparison.Ordinal);
        return (refusal.ErrorCode, (int)refusal.StatusCode) switch
        {
            (SmtpErrorCode.RecipientNotAccepted, >= 500) when IsAboutMailbox(details) => new(new(TryOutcome.Gone, why)),
            (SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted, >= 500) => new(new(TryOutcome.Refused, why)),
            (SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.MessageNotAccepted, not 421) => new(new(TryOutcome.Failed, why)), // a full mailbox, for example
            _ => new(new(TryOutcome.Failed, why), ConcernsAll: true), // they have no time, or don't take emails from us: somebody has to repair that
        };
    }

    /// <summary>
    /// There is no such mailbox, no such domain, the address makes no sense, it has moved, its domain takes no mail (RFC 7505), or it is switched
    /// off. That is all that IANA's list has about the mailbox itself and that doesn't pass.
    /// </summary>
    private static bool IsAboutMailbox(string details) => details is "5.1.1" or "5.1.2" or "5.1.3" or "5.1.6" or "5.1.10" or "5.2.1";

    [GeneratedRegex(@"^[245]\.[0-9]{1,3}\.[0-9]{1,3}(?![0-9.])")]
    private static partial Regex AtTheStart { get; }

    public void Dispose() => _hands.Dispose();

    /// <param name="ConcernsAll">Whether it would be the same for every other email.</param>
    private sealed record Try(TryResult Result, bool ConcernsAll = false);

    /// <summary>Notices when all of an email is on its way. After that MailKit sends only the dot that ends it, and waits.</summary>
    private sealed class HandingOver(Action whenDone) : ITransferProgress
    {
        public bool IsDone { get; private set; }

        public void Report(long bytesTransferred, long totalSize)
        {
            if (!IsDone && bytesTransferred >= totalSize)
            {
                IsDone = true;
                whenDone();
            }
        }

        public void Report(long bytesTransferred)
        {
            // only for what has no known size
        }
    }
}
