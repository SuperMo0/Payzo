using System.Threading.RateLimiting;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>
/// Hashing a PIN keeps a processor and 64 MB busy. So only as many are hashed at once as there are processors, a
/// hundred more wait, and everybody else is still served. One phone number gets ten turns a minute, or one person
/// could take them all.
/// </summary>
/// <remarks>
/// Take a turn only right before the PIN is hashed. ASP.NET Core's own rate limiting gives one out before it has read
/// the request, and then whoever sends theirs slowly keeps it.
/// </remarks>
internal sealed class PinTurns(RateLimits limits, Phones phones, SignInLog log) : IDisposable
{
    private const int MostAMinute = 10;

    private readonly ConcurrencyLimiter _processors =
        new(new() { PermitLimit = Environment.ProcessorCount, QueueLimit = 100 });

    /// <summary>Waits for a turn. Dispose it as soon as the PIN has been hashed.</summary>
    /// <param name="phone">A number that this person has proven, so nobody can use up somebody else's turns.</param>
    public async Task<PinTurn> TakeAsync(PhoneNumber phone, CancellationToken cancellationToken)
    {
        var limit = await limits.TakeAsync($"pins/{phones.Lookup(phone)}", MostAMinute, TimeSpan.FromMinutes(1));
        if (!limit.IsAllowed)
        {
            log.TooManyPinsAMinute();
            return new(limit, null);
        }

        var processor = await _processors.AcquireAsync(cancellationToken: cancellationToken);
        if (!processor.IsAcquired)
        {
            await limits.GiveBackAsync(limit);
        }

        return new(limit, processor);
    }

    /// <summary>For a turn in which no PIN was hashed.</summary>
    public Task GiveBackAsync(PinTurn turn) => limits.GiveBackAsync(turn.Limit);

    public void Dispose() => _processors.Dispose();
}

/// <param name="Limit">How many turns this phone number had.</param>
/// <param name="Processor">What keeps a processor for it, if the number may have another turn.</param>
internal sealed record PinTurn(RateLimit Limit, RateLimitLease? Processor) : IDisposable
{
    /// <summary>What to answer if this is no turn, because of too many tries or because the server is busy.</summary>
    public IResult? Refusal(HttpContext context) =>
        Processor is null ? SignInProblems.TooManyPins(context, Limit.EndsIn)
        : Processor.IsAcquired ? null
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    public void Dispose() => Processor?.Dispose();
}
