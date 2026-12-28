using BankMessages;
using Payzo.Server.Modules.Banks.Keeping;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <content>What the bank says by itself.</content>
internal sealed partial class GatewayConnection
{
    /// <summary>The name of the <see cref="PublishedKeys"/> for what anybody can have brought. The answers to our own questions have others.</summary>
    public const string AtTheDoor = "at-the-door";

    /// <remarks>
    /// The order matters. Before the signature is checked, nothing here costs much or changes anything, because anybody can get that far. After it, the
    /// payment is woken first and the message is kept last: if this server stops in between, the bank sends it again, and waking twice does no harm.
    /// </remarks>
    public async Task<TakenMessage> TakeMessageAsync(string message, CancellationToken cancellationToken)
    {
        if (SignedMessages.KindOf(message) is not { } kind || !NewsMessages.IsKnown(kind))
        {
            return new(MessageOutcome.NotFromThisBank);
        }

        OpenedMessage opened;
        try
        {
            var theirKeys = await keysAtTheDoor.OfAsync(KeysAddress, SignedMessages.KeyIdOf(message), http.CreateClient(HttpClientFor(gateway.Id)), cancellationToken);
            _ = await kept.IsRepeatAsync(new(kind, "1", Issuer, gateway.ClientId), "", cancellationToken);
            opened = await messages.OpenAsync(message, kind, sender: Issuer, receiver: gateway.ClientId, theirKeys);
        }
        catch (UncountedMessageException)
        {
            return new(MessageOutcome.WrongTime);
        }
        catch (BadMessageException)
        {
            return new(MessageOutcome.NotFromThisBank);
        }
        catch (UnreadableKeysException error)
        {
            return new(MessageOutcome.TryAgain, error.AskAgainAfter);
        }

        // Only now, or somebody else could use up what is for the bank.
        if (await limits.TakeAsync($"bank-messages/{gateway.Id}", settings.Value.MostMessagesAMinute, TimeSpan.FromMinutes(1)) is { IsAllowed: false } limit)
        {
            return new(MessageOutcome.TooMany, limit.EndsIn);
        }

        var envelope = new Envelope(kind, opened.Id, Sender: Issuer, Receiver: gateway.ClientId);
        if (await kept.IsRepeatAsync(envelope, opened.Text, cancellationToken) is { } isSame)
        {
            return new(isSame ? MessageOutcome.Taken : MessageOutcome.NumberUsed);
        }

        var (payment, report) = await WakeAsync(kind, opened.Text, cancellationToken);
        if (!await kept.KeepAsync(new(gateway.Id, envelope, opened.Text, opened.Jwt, opened.CheckedWith, payment, report), cancellationToken))
        {
            return new(MessageOutcome.NumberUsed); // since a moment ago
        }

        if (report is { } reason)
        {
            NeedsPeople(kind, gateway.Id, reason, payment);
        }

        return new(MessageOutcome.Taken);
    }

    /// <returns>The payment that the message names, if it is one of ours, and what is wrong with the message.</returns>
    private async Task<(Guid? Payment, MessageReport? Report)> WakeAsync(string kind, string text, CancellationToken cancellationToken)
    {
        Guid? payment = null;
        try
        {
            if (await payments.FindAsync(NewsMessages.UetrOf(kind, text), cancellationToken) is not { } told)
            {
                return (null, MessageReport.UnknownPayment);
            }

            payment = told.Order.Id;
            await payments.WakeAsync(told, NewsMessages.LinesOf(kind, text, told.Order, bank => Banks.Any(one => one.Id == bank)), cancellationToken);
            return (payment, null);
        }
        catch (AnswerDoesNotFitException)
        {
            return (payment, MessageReport.DoesNotFit);
        }
        catch (BadMessageException)
        {
            return (payment, MessageReport.Unreadable);
        }
    }

    /// <remarks>Nothing of what the bank wrote stands in here, because it can be anything.</remarks>
    [LoggerMessage(
        LogLevel.Error, "A {Kind} that {Connection} has sent by itself needs people to look at it: {Report}. It is kept, and nothing follows from it. It names payment {PaymentId}.",
        EventName = "BankMessageNeedsPeople")]
    private partial void NeedsPeople(string kind, string connection, MessageReport report, Guid? paymentId);
}
