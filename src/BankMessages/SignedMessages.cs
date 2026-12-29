using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BankMessages;

/// <summary>What stands on the envelope of a message.</summary>
/// <param name="Kind">The ISO name of the message inside, such as <c>camt.060.001.05</c>.</param>
/// <param name="Id">Its own number (<c>jti</c>). Each message has a new one, and one that is sent again keeps it.</param>
/// <param name="Sender">Who wrote it (<c>iss</c>).</param>
/// <param name="Receiver">For whom it is (<c>aud</c>).</param>
/// <param name="AnswerTo">The <paramref name="Id"/> of the question, if this is an answer.</param>
public sealed record Envelope(string Kind, string Id, string Sender, string Receiver, string? AnswerTo = null);

/// <summary>
/// What shows a bank that the payer has approved an order themselves: what their phone signed after Face ID or a fingerprint. ISO has no room for it, so
/// it travels beside the order. All but the last three have the names and the form of the W3C (Web Authentication, level 3), in base64url.
/// </summary>
/// <param name="Id">What the phone calls its key.</param>
/// <param name="PublicKey">The key that checks the signature. A bank that wants to be sure compares it with one that it has from another day.</param>
/// <param name="ClientDataJSON">What the phone was asked, with the challenge in it. That ends with the hash of what was approved.</param>
/// <param name="AuthenticatorData">What the phone says about itself, such as whether it has checked the person.</param>
/// <param name="Signature">Over the two before it.</param>
/// <param name="Salt">Belongs into the text that is hashed.</param>
/// <param name="Until">When nobody could approve the payment any more, such as 2026-12-29T13:05:12Z. It belongs into that text too.</param>
/// <param name="Fee">What the payer pays on top, such as 0.00. It belongs into that text too.</param>
public sealed record PayerApproval(string Id, string PublicKey, string ClientDataJSON, string AuthenticatorData, string Signature, string Salt, string Until, string Fee)
{
    /// <summary>Nothing of it, so that it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <param name="Text">The ISO message, not checked yet.</param>
/// <param name="AnswerTo">The number of the question, if this is an answer.</param>
/// <param name="CountsUntil">After this, nobody accepts it any more.</param>
/// <param name="CheckedWith">The sender's public key that fitted the signature. Whoever keeps the message keeps this beside it.</param>
/// <param name="Jwt">All of it, exactly as it came.</param>
public sealed record OpenedMessage(string Id, string Text, string? AnswerTo, DateTimeOffset CountsUntil, ECDsaSecurityKey CheckedWith, string Jwt)
{
    /// <summary>Never what it says, so that it can't end up in a log by accident.</summary>
    public override string ToString() => $"message {Id}";
}

/// <summary>
/// Puts messages into signed JWTs (RFC 7519) and takes them out again. The signature is always ES256. The other side's key
/// and the receiver never come from the message itself.
/// </summary>
public sealed class SignedMessages(TimeProvider time)
{
    /// <summary>How long a message counts, from the moment it was written.</summary>
    public static readonly TimeSpan CountsFor = TimeSpan.FromMinutes(5);

    /// <summary>Two computers never have exactly the same time.</summary>
    public static readonly TimeSpan ClocksDiffer = TimeSpan.FromSeconds(10);

    /// <summary>In characters. The receiver keeps the number for a while.</summary>
    private const int LongestId = 64;

    private const string TextClaim = "message";
    private const string AnswerToClaim = "in_reply_to";
    private const string ApprovalClaim = "approval";

    /// <summary>What the type of every message ends with (RFC 8725, section 3.11).</summary>
    private const string Ending = "+jwt";

    private static readonly JsonSerializerOptions AsTheW3CWritesIt = new(JsonSerializerDefaults.Web);

    private static readonly JsonWebTokenHandler Handler = new() { SetDefaultTimesOnTokenCreation = false, MapInboundClaims = false };

    /// <summary>Which key a message says it is signed with. Nothing about it is checked yet.</summary>
    /// <returns>Null if it names none, or isn't a JWT at all. Opening it then says so.</returns>
    public static string? KeyIdOf(string jwt) => Peek(jwt, token => token.Kid);

    /// <summary>What a message says it is, such as <see cref="IsoMessages.MoneyMoved"/>. Nothing about it is checked yet, so opening it needs the same kind.</summary>
    /// <returns>Null if it says nothing, or something that isn't a message like ours.</returns>
    public static string? KindOf(string jwt) => Peek(jwt, token => token.Typ) is { } type && type.EndsWith(Ending, StringComparison.Ordinal) ? type[..^Ending.Length] : null;

    /// <summary>Looks at the header of something that anybody can have written.</summary>
    private static string? Peek(string jwt, Func<JsonWebToken, string> look)
    {
        try
        {
            return Handler.CanReadToken(jwt) ? look(Handler.ReadJsonWebToken(jwt)) : null;
        }
        catch (Exception) // CanReadToken looks only at the dots and letters, and behind them can be anything
        {
            return null;
        }
    }

    /// <param name="notAfter">When the message must not count any more, if that is earlier than usual.</param>
    /// <param name="approval">What the payer's phone signed. Only an order has it. Whoever doesn't know it can read the message all the same.</param>
    public string Sign(Envelope envelope, string text, SecurityKey key, DateTimeOffset? notAfter = null, PayerApproval? approval = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var usual = now + CountsFor;
        var claims = new Dictionary<string, object> { [JwtRegisteredClaimNames.Jti] = envelope.Id, [TextClaim] = text };
        if (envelope.AnswerTo is { } question)
        {
            claims[AnswerToClaim] = question;
        }

        if (approval is not null)
        {
            claims[ApprovalClaim] = JsonSerializer.SerializeToElement(approval, AsTheW3CWritesIt);
        }

        return Handler.CreateToken(new SecurityTokenDescriptor
        {
            TokenType = TypeOf(envelope.Kind),
            Issuer = envelope.Sender,
            Audience = envelope.Receiver,
            IssuedAt = now,
            Expires = notAfter?.UtcDateTime is { } early && early < usual ? early : usual,
            Claims = claims,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256),
        });
    }

    /// <summary>Opens a question, or a message that somebody sends without being asked.</summary>
    /// <param name="jwt">What came.</param>
    /// <param name="kind">What it has to be.</param>
    /// <param name="sender">Who has to have sent it.</param>
    /// <param name="receiver">What the sender calls us.</param>
    /// <param name="keys">The sender's public keys, from a source that isn't the message.</param>
    /// <exception cref="UncountedMessageException">All of these fit, and the message is too old, for example.</exception>
    /// <exception cref="BadMessageException">One of these doesn't fit.</exception>
    public async Task<OpenedMessage> OpenAsync(string jwt, string kind, string sender, string receiver, IEnumerable<SecurityKey> keys)
    {
        var (message, isCurrent) = await CheckAsync(jwt, kind, sender, receiver, keys);
        return message.AnswerTo is not null ? throw new BadMessageException("It is an answer, and a question was expected.")
            : isCurrent ? message
            : throw new UncountedMessageException(WhyUncounted.WrongTime, message);
    }

    /// <summary>Opens an answer, which has to belong to one question.</summary>
    /// <inheritdoc cref="OpenAsync" />
    /// <param name="questionId">The number of that question.</param>
    public async Task<OpenedMessage> OpenAnswerAsync(
        string jwt, string questionId, string kind, string sender, string receiver, IEnumerable<SecurityKey> keys)
    {
        var (message, isCurrent) = await CheckAsync(jwt, kind, sender, receiver, keys);
        // The question comes first. Whoever hears "the wrong time" can rely on it that this is the answer to their own question.
        return message.AnswerTo != questionId ? throw new UncountedMessageException(WhyUncounted.AnotherQuestion, message)
            : isCurrent ? message
            : throw new UncountedMessageException(WhyUncounted.WrongTime, message);
    }

    /// <summary>No other token passes for a message, and no message for one of another kind (RFC 8725, section 3.11).</summary>
    private static string TypeOf(string kind) => $"{kind}{Ending}";

    /// <returns>A message that is really from the sender, and whether it counts now. That is said apart, because it is their word also if it doesn't.</returns>
    private async Task<(OpenedMessage Message, bool IsCurrent)> CheckAsync(
        string jwt, string kind, string sender, string receiver, IEnumerable<SecurityKey> keys)
    {
        var token = await Handler.ValidateTokenAsync(jwt, new TokenValidationParameters
        {
            ValidTypes = [TypeOf(kind)],
            ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
            ValidIssuer = sender,
            ValidAudience = receiver,
            IssuerSigningKeys = keys,
            TryAllIssuerSigningKeys = false,
            ValidateLifetime = false, // below, once everything else is right
        });
        if (!token.IsValid)
        {
            // What the library says can quote the message, so only the name of the mistake goes on.
            throw new BadMessageException($"Its envelope isn't right: {token.Exception.GetType().Name}.");
        }

        var opened = (JsonWebToken)token.SecurityToken;
        if (opened.Id.Length is 0 or > LongestId || opened.Id.Any(char.IsControl) || !opened.TryGetPayloadValue<string>(TextClaim, out var text))
        {
            throw new BadMessageException("It has no number that counts, or nothing in it.");
        }

        // The year 1, if it doesn't say when. That is over in any case.
        var expires = new DateTimeOffset(DateTime.SpecifyKind(opened.ValidTo, DateTimeKind.Utc));
        var answerTo = opened.TryGetPayloadValue<string>(AnswerToClaim, out var question) ? question : null;
        return (new(opened.Id, text, answerTo, expires, (ECDsaSecurityKey)opened.SigningKey, jwt), IsCurrent(opened.IssuedAt, opened.ValidTo));
    }

    /// <remarks>How long it counts comes first: a time at the end of the calendar has no room for the ten seconds.</remarks>
    private bool IsCurrent(DateTime issuedAt, DateTime expires)
    {
        var now = time.GetUtcNow().UtcDateTime;
        return expires - issuedAt <= CountsFor && issuedAt < now + ClocksDiffer && now < expires + ClocksDiffer;
    }
}
