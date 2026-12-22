using System.Text.Json;
using System.Text.Json.Serialization;

namespace BankMessages;

/// <summary>
/// Asks a bank how a payment stands. ISO 20022 has no message for a customer's side that asks this, so the question is our
/// own. The answer holds two ISO messages from the same moment. docs/adr/0004-bank-connection.md says more.
/// </summary>
/// <param name="Bank">Which bank. Several can share one gateway.</param>
/// <param name="EndToEndId">The partner's own reference, as in the order.</param>
/// <param name="Uetr">The second reference, which goes along from bank to bank.</param>
public sealed record PaymentQuestion(
    [property: JsonPropertyName("bank")] string Bank,
    [property: JsonPropertyName("endToEndId")] string EndToEndId,
    [property: JsonPropertyName("uetr")] Guid Uetr)
{
    /// <summary>What it is called on its envelope.</summary>
    public const string Kind = "payment-question";

    public string Write() => OwnMessages.Write(this);

    /// <exception cref="BadMessageException">It isn't a question like this.</exception>
    public static PaymentQuestion Read(string text) => OwnMessages.Read<PaymentQuestion>(text) is var question
        && question.EndToEndId.Length is > 0 and <= LongestReference && !question.EndToEndId.Any(char.IsControl)
            ? question
            : throw new BadMessageException("Its reference can't be one.");

    /// <summary>What ISO has room for.</summary>
    private const int LongestReference = 35;
}

/// <param name="IsKnown">False if this partner never sent the bank a payment with these references.</param>
/// <param name="Status">How it stands: a <see cref="IsoMessages.PaymentStatus"/>. Null if this isn't the payer's bank.</param>
/// <param name="Lines">What this bank booked for it: a <see cref="IsoMessages.PaymentLines"/>. Null if the payment isn't known.</param>
public sealed record PaymentAnswer(
    [property: JsonPropertyName("isKnown")] bool IsKnown,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("lines")] string? Lines)
{
    /// <summary>What it is called on its envelope.</summary>
    public const string Kind = "payment-answer";

    public string Write() => OwnMessages.Write(this);

    /// <exception cref="BadMessageException">It isn't an answer like this, or says that it knows a payment and nothing about it.</exception>
    public static PaymentAnswer Read(string text) =>
        OwnMessages.Read<PaymentAnswer>(text) is var answer && answer.IsKnown == answer.Lines is not null && (answer.IsKnown || answer.Status is null)
            ? answer
            : throw new BadMessageException("It doesn't say whether the bank knows the payment.");
}

/// <summary>The messages for which ISO has none. They are JSON, and nothing in them may be missing or new.</summary>
internal static class OwnMessages
{
    private static readonly JsonSerializerOptions Strict = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
    };

    public static string Write<T>(T message) => JsonSerializer.Serialize(message, Strict);

    public static T Read<T>(string text)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, Strict) ?? throw new BadMessageException("There is nothing in it.");
        }
        catch (JsonException)
        {
            throw new BadMessageException($"It isn't a {typeof(T).Name}.");
        }
    }
}
