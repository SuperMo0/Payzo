using System.Text.Json;
using BankMessages;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Keeping;

/// <param name="Connection">Through which connection it goes, by the id in the settings.</param>
/// <param name="Envelope">What stands on it.</param>
/// <param name="Text">What it says.</param>
/// <param name="Signed">All of it, exactly as it goes out or came in.</param>
/// <param name="CheckedWith">The sender's key that fits the signature. Only its public half is kept.</param>
/// <param name="PaymentId">Null if a bank writes about a payment that Payzo doesn't know.</param>
/// <param name="Report">Why people have to look at it, if they have to.</param>
internal sealed record BankMessage(
    string Connection, Envelope Envelope, string Text, string Signed, ECDsaSecurityKey CheckedWith, Guid? PaymentId, MessageReport? Report = null)
{
    /// <summary>Never what it says, so that it can't end up in a log by accident.</summary>
    public override string ToString() => $"a {Envelope.Kind} from {Envelope.Sender}";
}

/// <summary>
/// Keeps the messages between Payzo and banks about payments, each locked so that nobody can open it on a server
/// (docs/adr/0010-kept-messages.md). Never give it one about a balance: that is shown and forgotten.
/// </summary>
internal sealed partial class KeptMessages(BanksDbContext database, IBankingKeys keys, KeyedHash hash, TimeProvider time, ILogger<KeptMessages> logger)
{
    private static readonly JsonWebTokenHandler Handler = new();

    /// <summary>
    /// Adds a message, once for each sender and number, in a transaction of its own. If it throws, the message isn't kept: then an order
    /// must not go out, and an answer must not end anything. Never call it while a transaction is open that others wait for.
    /// </summary>
    /// <returns>
    /// True if the message is there now, also if it was there before. False if its sender has given the same number to another one. That
    /// one stays, and this one isn't kept.
    /// </returns>
    public async Task<bool> KeepAsync(BankMessage message, CancellationToken cancellationToken)
    {
        var envelope = message.Envelope;
        // Not of the signed message: whoever sends one again signs it anew. And with a key, because somebody who knows the payment could
        // otherwise try account numbers until the hash is right.
        var fingerprint = hash.Of("bank-message", $"{envelope.Kind}\n{envelope.AnswerTo}\n{message.Signed}");
        var both = JsonSerializer.SerializeToNode(MessageKeys.PublicHalfOf(message.CheckedWith))!;
        if (message.CheckedWith.PrivateKeyStatus != PrivateKeyStatus.DoesNotExist)
        {
            both["d"] = Base64UrlEncoder.Encode(message.CheckedWith.ECDsa.ExportParameters(includePrivateParameters: true).D);
        }

        var checkedWith = both.ToJsonString();
        var locked = Handler.EncryptToken(message.Signed, new EncryptingCredentials(keys.Archive, SecurityAlgorithms.RsaOAEP, SecurityAlgorithms.Aes256CbcHmacSha512));

        Keeping(message.Signed);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isKept = await database.Database.ExecuteSqlAsync(
            $"""
            insert into banks.kept_messages (sender, number, fingerprint, connection, kind, payment_id, report, checked_with, message, kept_at)
            values (
              {envelope.Sender}, {envelope.Id}, {fingerprint}, {message.Connection}, {envelope.Kind}, {message.PaymentId}, {message.Report?.ToString()},
              {checkedWith}::jsonb, {locked}, {time.GetUtcNow()})
            on conflict do nothing
            """,
            cancellationToken) == 1
            || await database.KeptMessages.AnyAsync(
                one => one.Sender == envelope.Sender && one.Number == envelope.Id && one.Fingerprint == fingerprint, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (!isKept)
        {
            NumberUsedTwice(envelope.Kind, message.PaymentId, envelope.Sender);
        }

        return isKept;
    }

    [LoggerMessage(LogLevel.Debug, "Keeping {Signed}.")]
    private partial void Keeping(string signed);

    [LoggerMessage(LogLevel.Error, "A {Kind} about payment {PaymentId} has the number of another message from {Sender}. It isn't kept, and counts for nothing.")]
    private partial void NumberUsedTwice(string kind, Guid? paymentId, string sender);
}
