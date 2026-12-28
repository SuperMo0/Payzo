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

    private readonly ConcurrentDictionary<Uri, OtherSide> _known = new();

    /// <param name="address">Where the other side publishes its keys.</param>
    /// <param name="keyId">The key that a message names.</param>
    /// <param name="http">Asks there.</param>
    /// <param name="isFromAnybody">
    /// True for a message that anybody can have brought. Such messages have a turn of their own for asking, so they never use up that of the
    /// others: the answer to our own question always finds a new key. And whoever brought one and hangs up doesn't stop the question.
    /// </param>
    /// <exception cref="UnreadableKeysException">There is no answer, and what we know is too old.</exception>
    public async Task<IReadOnlyList<SecurityKey>> OfAsync(
        Uri address, string? keyId, HttpClient http, CancellationToken cancellationToken, bool isFromAnybody = false)
    {
        var side = _known.GetOrAdd(address, _ => new());
        if (Find() is { } enough)
        {
            return enough;
        }

        // One after the other: whoever has waited here usually finds what the one before them has brought.
        await side.Turn.WaitAsync(cancellationToken);
        try
        {
            return Find() ?? await AskAsync();
        }
        finally
        {
            side.Turn.Release();
        }

        // Null if somebody has to ask now.
        IReadOnlyList<SecurityKey>? Find()
        {
            var (now, known) = (time.GetUtcNow(), side.Known);
            var counts = now - known.From < CountFor;
            if (counts && now - known.From < AskAgainAfter && known.Keys.Any(key => key.KeyId == keyId))
            {
                return known.Keys;
            }

            var mayAsk = now - (isFromAnybody ? known.AskedForAnybodyAt : known.AskedAt) >= AskAtMostEvery;
            return mayAsk || (!counts && !isFromAnybody) ? null
                : counts ? known.Keys
                : throw new UnreadableKeysException(address, new TimeoutException("Somebody has just asked in vain."));
        }

        async Task<IReadOnlyList<SecurityKey>> AskAsync()
        {
            var now = time.GetUtcNow();
            var before = side.Known = side.Known with { AskedForAnybodyAt = now }; // first of all, so that it holds whatever happens now
            var counts = now - before.From < CountFor;
            try
            {
                var published = JsonWebKeySet.Create(await http.GetStringAsync(address, isFromAnybody ? CancellationToken.None : cancellationToken));
                side.Known = before with { Keys = [.. published.GetSigningKeys(), .. before.Keys], From = now, AskedAt = isFromAnybody ? before.AskedAt : now };
            }
            catch (Exception) when (counts && (isFromAnybody || !cancellationToken.IsCancellationRequested))
            {
                side.Known = before with { AskedAt = isFromAnybody ? before.AskedAt : now };
            }
            catch (Exception error) when (isFromAnybody || !cancellationToken.IsCancellationRequested)
            {
                throw new UnreadableKeysException(address, error);
            }

            return side.Known.Keys;
        }
    }

    private sealed class OtherSide
    {
        private volatile KeySet _known = new([], default, default, default);

        /// <summary>Whoever has it may ask, and only they change <see cref="Known"/>.</summary>
        public SemaphoreSlim Turn { get; } = new(1);

        public KeySet Known
        {
            get => _known;
            set => _known = value;
        }
    }

    /// <param name="From">When the other side said that these are its keys. The year 1, if it never has.</param>
    /// <param name="AskedAt">When we last asked for the sake of an answer to our own question, also in vain if we had keys that counted.</param>
    /// <param name="AskedForAnybodyAt">When we last asked at all.</param>
    private sealed record KeySet(IReadOnlyList<SecurityKey> Keys, DateTimeOffset From, DateTimeOffset AskedAt, DateTimeOffset AskedForAnybodyAt);
}
