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
/// <param name="isForAnybody">
/// True for messages that anybody can have brought. Those get an instance of their own, so that nothing that strangers do ever touches the answers to
/// our own questions. Whoever brings one and hangs up doesn't stop the question. And as long as we may not ask, a key that we don't know isn't called wrong.
/// </param>
public sealed class PublishedKeys(TimeProvider time, bool isForAnybody = false)
{
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan CountFor = TimeSpan.FromHours(1);

    /// <summary>Whoever invents names of keys can't make us ask more often than this.</summary>
    private static readonly TimeSpan AskAtMostEvery = TimeSpan.FromMinutes(5);

    /// <summary>For all of the answer. The time limits of an HTTP client can end with its first line, and others wait behind this question.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>One, or two while they change it. A set with many more is a mistake, or wants us to run out of room.</summary>
    private const int MostKeys = 20;

    private readonly ConcurrentDictionary<Uri, OtherSide> _sides = new();

    /// <param name="address">Where the other side publishes its keys.</param>
    /// <param name="keyId">The key that a message names.</param>
    /// <param name="http">Asks there.</param>
    /// <exception cref="UnreadableKeysException">
    /// There is no answer, and what we know is too old. Or anybody can have brought the message, and we may not ask yet whether its key is a new one.
    /// </exception>
    public async Task<IReadOnlyList<SecurityKey>> OfAsync(Uri address, string? keyId, HttpClient http, CancellationToken cancellationToken)
    {
        var side = _sides.GetOrAdd(address, _ => new());
        // One after the other: whoever has waited here finds what the one before them has brought, also if that is nothing.
        var failed = side.Failed;
        await side.Turn.WaitAsync(cancellationToken);
        try
        {
            var now = time.GetUtcNow();
            var (counts, isThere) = (now - side.From < CountFor, side.Keys.Any(key => key.KeyId == keyId));
            if (isThere && now - side.From < AskAgainAfter)
            {
                return side.Keys;
            }

            var willDo = counts && (isThere || !isForAnybody);
            var wait = side.AskedAt + AskAtMostEvery - now;
            if (wait > TimeSpan.Zero && (willDo || isForAnybody || side.Failed != failed))
            {
                return willDo ? side.Keys : throw new UnreadableKeysException(address, wait);
            }

            try
            {
                using var enough = new CancellationTokenSource(Patience, time);
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(enough.Token, isForAnybody ? CancellationToken.None : cancellationToken);
                IReadOnlyList<SecurityKey> published = [.. JsonWebKeySet.Create(await http.GetStringAsync(address, stop.Token)).GetSigningKeys()];
                (side.Keys, side.From, side.AskedAt) = published.Count <= MostKeys ? (published, now, now) : throw new InvalidOperationException($"There are {published.Count} keys.");
            }
            catch (Exception error) when (isForAnybody || !cancellationToken.IsCancellationRequested)
            {
                (side.AskedAt, side.Failed) = (now, side.Failed + 1);
                if (!willDo)
                {
                    throw new UnreadableKeysException(address, AskAtMostEvery, error);
                }
            }

            return side.Keys;
        }
        finally
        {
            side.Turn.Release();
        }
    }

    /// <summary>What we know of one other side. Only whoever has the turn changes it.</summary>
    private sealed class OtherSide
    {
        public SemaphoreSlim Turn { get; } = new(1);

        public IReadOnlyList<SecurityKey> Keys { get; set; } = [];

        /// <summary>When the other side said that these are its keys. The year 1, if it never has.</summary>
        public DateTimeOffset From { get; set; }

        /// <summary>When we last asked, also in vain.</summary>
        public DateTimeOffset AskedAt { get; set; }

        /// <summary>How many of our questions were in vain. Whoever waits for the turn sees from it whether the one before them was.</summary>
        public int Failed { get; set; }
    }
}
