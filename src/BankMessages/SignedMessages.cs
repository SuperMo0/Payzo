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

/// <param name="Text">The ISO message, not checked yet.</param>
/// <param name="CountsUntil">After this, nobody accepts it any more.</param>
/// <param name="CheckedWith">The sender's public key that fitted the signature. Whoever keeps the message keeps this beside it.</param>
public sealed record OpenedMessage(string Id, string Text, DateTimeOffset CountsUntil, ECDsaSecurityKey CheckedWith);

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

    private static readonly JsonWebTokenHandler Handler = new() { SetDefaultTimesOnTokenCreation = false, MapInboundClaims = false };

    /// <summary>Which key a message says it is signed with. Nothing about it is checked yet.</summary>
    /// <returns>Null if it names none, or isn't a JWT at all. Opening it then says so.</returns>
    public static string? KeyIdOf(string jwt)
    {
        try
        {
            return Handler.CanReadToken(jwt) ? Handler.ReadJsonWebToken(jwt).Kid : null;
        }
        catch (ArgumentException) // CanReadToken looks only at the dots and letters
        {
            return null;
        }
    }

    /// <param name="notAfter">When the message must not count any more, if that is earlier than usual.</param>
    public string Sign(Envelope envelope, string text, SecurityKey key, DateTimeOffset? notAfter = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var usual = now + CountsFor;
        var claims = new Dictionary<string, object> { [JwtRegisteredClaimNames.Jti] = envelope.Id, [TextClaim] = text };
        if (envelope.AnswerTo is { } question)
        {
            claims[AnswerToClaim] = question;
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

    /// <summary>Opens a question.</summary>
    /// <param name="jwt">What came.</param>
    /// <param name="kind">What it has to be.</param>
    /// <param name="sender">Who has to have sent it.</param>
    /// <param name="receiver">What the sender calls us.</param>
    /// <param name="keys">The sender's public keys, from a source that isn't the message.</param>
    /// <exception cref="BadMessageException">One of these doesn't fit, or the message is too old.</exception>
    public async Task<OpenedMessage> OpenAsync(string jwt, string kind, string sender, string receiver, IEnumerable<SecurityKey> keys)
    {
        var (message, answerTo) = await CheckAsync(jwt, kind, sender, receiver, keys);
        return answerTo is null ? message : throw new BadMessageException("It is an answer, and a question was expected.");
    }

    /// <summary>Opens an answer, which has to belong to one question.</summary>
    /// <inheritdoc cref="OpenAsync" />
    /// <param name="questionId">The number of that question.</param>
    public async Task<OpenedMessage> OpenAnswerAsync(
        string jwt, string questionId, string kind, string sender, string receiver, IEnumerable<SecurityKey> keys)
    {
        var (message, answerTo) = await CheckAsync(jwt, kind, sender, receiver, keys);
        return answerTo == questionId ? message : throw new BadMessageException("It answers another question.");
    }

    /// <summary>No other token passes for a message, and no message for one of another kind (RFC 8725, section 3.11).</summary>
    private static string TypeOf(string kind) => $"{kind}+jwt";

    private async Task<(OpenedMessage Message, string? AnswerTo)> CheckAsync(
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
            LifetimeValidator = (_, expires, message, _) => IsCurrent(((JsonWebToken)message).IssuedAt, expires),
        });
        if (!token.IsValid)
        {
            // What the library says can quote the message, so only the name of the mistake goes on.
            throw new BadMessageException($"Its envelope isn't right: {token.Exception.GetType().Name}.");
        }

        var opened = (JsonWebToken)token.SecurityToken;
        return opened.Id.Length is > 0 and <= LongestId && !opened.Id.Any(char.IsControl) && opened.TryGetPayloadValue<string>(TextClaim, out var text)
            ? (new(opened.Id, text, opened.ValidTo, (ECDsaSecurityKey)opened.SigningKey), opened.TryGetPayloadValue<string>(AnswerToClaim, out var question) ? question : null)
            : throw new BadMessageException("It has no number that counts, or nothing in it.");
    }

    private bool IsCurrent(DateTime issuedAt, DateTime? expires)
    {
        var now = time.GetUtcNow().UtcDateTime;
        return issuedAt < now + ClocksDiffer && now < expires + ClocksDiffer && expires - issuedAt <= CountsFor;
    }
}
