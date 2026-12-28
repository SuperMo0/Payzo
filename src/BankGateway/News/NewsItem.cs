using Microsoft.AspNetCore.DataProtection;

namespace BankGateway.News;

/// <summary>
/// A message that the gateway has for a partner by itself. It is written down before it is sent, so that it gets there also if the program stops,
/// or the partner doesn't answer today.
/// </summary>
internal sealed class NewsItem
{
    /// <summary>After this, nobody tries any more. The partner has asked by itself long before.</summary>
    public static readonly TimeSpan CountsFor = TimeSpan.FromDays(7);

    /// <summary>It stays for a while after it was sent, so that the gateway knows what it has said. Longer than <see cref="LookThroughDays"/> looks back.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(14);

    /// <summary>The topic of the message that says how a payment has ended.</summary>
    public const string Ending = "ending";

    /// <summary>Also the number of the message (<c>jti</c>), the same each time it is sent. So the partner notices that it has it already.</summary>
    public required Guid Id { get; init; }

    public required string Partner { get; init; }

    /// <summary>The partner's reference of the payment.</summary>
    public required string Reference { get; init; }

    /// <summary>What it is about: <see cref="Ending"/>, or a line (<see cref="TopicOf"/>). There is one message about each.</summary>
    public required string Topic { get; init; }

    /// <summary>The ISO name of the message, such as <c>camt.054.001.08</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>
    /// The ISO message, encrypted, because it has account numbers and an amount. It isn't written anew for each try: a partner refuses a number that
    /// it knows with another text. Only the signature and the time on the envelope are new.
    /// </summary>
    public required string Text { get; init; }

    public required DateTimeOffset NotedAt { get; init; }

    public int Tries { get; init; }

    /// <summary>When it is sent, or sent again. Null once the partner has it, or once nobody tries any more.</summary>
    public DateTimeOffset? TryAt { get; init; }

    /// <param name="bank">Two banks can have the same reference for two lines.</param>
    /// <param name="line">The bank's reference.</param>
    public static string TopicOf(string bank, string line) => $"{bank}/{line}";

    public static string Protect(IDataProtectionProvider protection, string partner, Guid id, string text) => ProtectorOf(protection, partner, id).Protect(text);

    /// <exception cref="System.Security.Cryptography.CryptographicException">Its key is gone, or somebody has changed it.</exception>
    public string Open(IDataProtectionProvider protection) => ProtectorOf(protection, Partner, Id).Unprotect(Text);

    private static IDataProtector ProtectorOf(IDataProtectionProvider protection, string partner, Guid id) =>
        protection.CreateProtector("bank-gateway.news", partner, $"{id}");
}

/// <summary>Up to where the gateway has looked through the days of one bank (<see cref="LookThroughDays"/>).</summary>
internal sealed class DayLook
{
    public required string Bank { get; init; }

    /// <summary>When the gateway began to tell partners what this bank books. What was booked before is no news.</summary>
    public required DateTimeOffset Began { get; init; }

    /// <summary>When it last looked, and got an answer.</summary>
    public required DateTimeOffset LookedAt { get; init; }

    public required DateTimeOffset NextAt { get; init; }
}
