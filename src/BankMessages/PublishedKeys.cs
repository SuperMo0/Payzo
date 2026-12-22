using System.Collections.Concurrent;
using Microsoft.IdentityModel.Tokens;

namespace BankMessages;

/// <summary>
/// The public keys of the other side, from the address in our settings. They are asked for every 15 minutes, and at once
/// when a message names a key that isn't among them. A stolen key that the other side has taken out counts for an hour at
/// most.
/// </summary>
/// <remarks>
/// Microsoft's <c>ConfigurationManager</c> is close to this. But after a quiet time it answers with the keys it has,
/// however old they are, and asks for new ones only then.
/// </remarks>
public sealed class PublishedKeys(TimeProvider time)
{
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan CountFor = TimeSpan.FromHours(1);

    /// <summary>Whoever invents names of keys can't make us ask more often than this.</summary>
    private static readonly TimeSpan AskAtMostEvery = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<Uri, KeySet> _known = new();

    /// <param name="address">Where the other side publishes its keys.</param>
    /// <param name="keyId">The key that a message names.</param>
    /// <param name="http">Asks there.</param>
    /// <exception cref="HttpRequestException">There is no answer, and what we know is too old.</exception>
    public async Task<IReadOnlyList<SecurityKey>> OfAsync(Uri address, string? keyId, HttpClient http, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var known = _known.GetValueOrDefault(address);
        var counts = known is not null && now - known.From < CountFor;
        if (counts && (now - known!.AskedAt < AskAtMostEvery || (now - known.From < AskAgainAfter && known.Keys.Any(key => key.KeyId == keyId))))
        {
            return known.Keys;
        }

        try
        {
            var published = JsonWebKeySet.Create(await http.GetStringAsync(address, cancellationToken));
            _known[address] = known = new([.. published.GetSigningKeys()], From: now, AskedAt: now);
        }
        catch (Exception) when (counts && !cancellationToken.IsCancellationRequested)
        {
            _known[address] = known! with { AskedAt = now };
        }
        catch (Exception error) when (error is not HttpRequestException && !cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("It took too long, or what is there is no key set.", error);
        }

        return known!.Keys;
    }

    /// <param name="From">When the other side said that these are its keys.</param>
    /// <param name="AskedAt">When we last asked, also in vain.</param>
    private sealed record KeySet(IReadOnlyList<SecurityKey> Keys, DateTimeOffset From, DateTimeOffset AskedAt);
}
