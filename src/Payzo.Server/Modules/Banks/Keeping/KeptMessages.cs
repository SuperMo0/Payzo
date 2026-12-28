using System.Text.Json;
using BankMessages;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Keeping;

/// <param name="Connection">Through which connection it goes, by the id in the settings.</param>
/// <param name="Envelope">What stands on it.</param>
/// <param name="Text">What it says.</param>
/// <param name="Signed">All of it, exactly as it goes out or came in.</param>
/// <param name="CheckedWith">The sender's key that fits the signature. Only its public half is kept.</param>
/// <param name="PaymentId">
/// The payment that Payzo wrote or asked about. What came back can be about another one. Null if a bank writes about a payment that Payzo doesn't
/// know.
/// </param>
/// <param name="Report">Why people have to look at it, if they have to.</param>
/// <param name="IsOurs">Whether Payzo wrote it. Each of those has a number that never was there before, also if an order is sent again.</param>
internal sealed record BankMessage(
    string Connection, Envelope Envelope, string Text, string Signed, ECDsaSecurityKey CheckedWith, Guid? PaymentId, MessageReport? Report = null, bool IsOurs = false)
{
    /// <summary>Never what it says, so that it can't end up in a log by accident.</summary>
    public override string ToString() => $"a {Envelope.Kind} from {Envelope.Sender}";
}

/// <summary>
/// Keeps the messages between Payzo and banks about payments, each locked so that nobody can open it on a server
/// (docs/adr/0010-kept-messages.md). Never give it one about a balance: that is shown and forgotten.
/// </summary>
internal sealed partial class KeptMessages(BanksDbContext database, IBankingKeys keys, KeyedHash hash, IAuditLog audit, TimeProvider time, ILogger<KeptMessages> logger)
{
    private static readonly JsonWebTokenHandler Handler = new();

    /// <summary>
    /// Adds a message, once for each sender and number, in a transaction of its own. If it throws, the message isn't kept: then an order
    /// must not go out, and an answer must not end anything. Never call it while a transaction is open that others wait for.
    /// </summary>
    /// <returns>
    /// True if the message is there now. That of a bank can have been there before, if the bank sent it twice. False if its sender has given the
    /// same number to another one. That one stays, and this one isn't kept.
    /// </returns>
    public async Task<bool> KeepAsync(BankMessage message, CancellationToken cancellationToken)
    {
        var envelope = message.Envelope;
        var fingerprint = message.IsOurs ? null : FingerprintOf(envelope, message.Text); // ours need none, so there is nothing to try
        var checkedWith = JsonSerializer.Serialize(MessageKeys.PublicHalfOf(message.CheckedWith));
        var locked = Handler.EncryptToken(message.Signed, new EncryptingCredentials(keys.Archive, SecurityAlgorithms.RsaOAEP, SecurityAlgorithms.Aes256CbcHmacSha512));

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isNew = await database.Database.ExecuteSqlAsync(
            $"""
            insert into banks.kept_messages (sender, number, fingerprint, connection, kind, payment_id, report, checked_with, message, kept_at)
            values (
              {envelope.Sender}, {envelope.Id}, {fingerprint}, {message.Connection}, {envelope.Kind}, {message.PaymentId}, {message.Report?.ToString()},
              {checkedWith}::jsonb, {locked}, {time.GetUtcNow()})
            on conflict do nothing
            """,
            cancellationToken) == 1;
        var isKept = isNew || (fingerprint is not null && await database.KeptMessages.AnyAsync(
            one => one.Sender == envelope.Sender && one.Number == envelope.Id && one.Fingerprint == fingerprint, cancellationToken));
        if (isNew && !message.IsOurs && message.Report is null)
        {
            await NoteKeyAsync(message, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        if (!isKept)
        {
            NumberUsedTwice(envelope.Kind, message.PaymentId, envelope.Sender);
        }

        return isKept;
    }

    /// <summary>
    /// The first message that a key of a bank has checked takes that key into the audit log, whose checkpoints give it a date. So a bank can't say
    /// years later that the key was never its own (BANK-7). It is in the same transaction, so no message is kept without it.
    /// </summary>
    private async Task NoteKeyAsync(BankMessage message, CancellationToken cancellationToken)
    {
        // Worked out by us, because what the bank itself calls the key can be anything.
        var fingerprint = new AuditFingerprint(message.CheckedWith.ComputeJwkThumbprint());
        var isNew = await database.Database.ExecuteSqlAsync(
            $"insert into banks.seen_keys (connection, fingerprint, seen_at) values ({message.Connection}, {fingerprint.ToString()}, {time.GetUtcNow()}) on conflict do nothing",
            cancellationToken) == 1;
        if (isNew)
        {
            await audit.AddAsync(
                database.Database, new(AuditActor.Payzo, PaymentId: null, LedgerEntryId: null, new AuditDetails.BankKeySeen(new(message.Connection), fingerprint)), cancellationToken);
        }
    }

    /// <summary>
    /// Whether a bank has sent this message before. It says so only for the moment: another copy of the server can be keeping it just now, and
    /// <see cref="KeepAsync"/> finds that.
    /// </summary>
    /// <returns>Null if its number is new. Otherwise whether it is the same message, and not another one under this number.</returns>
    public async Task<bool?> IsRepeatAsync(Envelope envelope, string text, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var known = await database.KeptMessages.Where(one => one.Sender == envelope.Sender && one.Number == envelope.Id).Select(one => new { one.Fingerprint }).SingleOrDefaultAsync(cancellationToken);
        if (known is null)
        {
            return null;
        }

        var isSame = known.Fingerprint == FingerprintOf(envelope, text);
        if (!isSame)
        {
            NumberUsedTwice(envelope.Kind, paymentId: null, envelope.Sender);
        }

        return isSame;
    }

    /// <summary>
    /// Not of the signed message: whoever sends one again signs it anew. And with a key, because somebody who knows the payment could
    /// otherwise try account numbers until the hash is right.
    /// </summary>
    private string FingerprintOf(Envelope envelope, string text) => hash.Of("bank-message", $"{envelope.Kind}\n{envelope.AnswerTo}\n{text}");

    [LoggerMessage(LogLevel.Error, "A {Kind} about payment {PaymentId} has the number of another message from {Sender}. It isn't kept, and counts for nothing.")]
    private partial void NumberUsedTwice(string kind, Guid? paymentId, string sender);
}
