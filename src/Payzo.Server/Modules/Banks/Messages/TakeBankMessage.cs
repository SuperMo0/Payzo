using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Operations;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Messages;

/// <summary>
/// The door at which banks bring what they say by themselves (docs/adr/0004-bank-connection.md). Nobody signs in here, because the signature on
/// the message is the proof. So anybody can knock, and whoever isn't the bank learns nothing and changes nothing.
/// </summary>
internal static class TakeBankMessage
{
    /// <summary>In bytes. A message about one payment has about 2,000. Only what fits in here is ever read.</summary>
    private const int LargestMessage = 64 * 1024;

    /// <summary>For whoever brings a message while something of ours doesn't work.</summary>
    private static readonly TimeSpan InAMoment = TimeSpan.FromSeconds(10);

    public static void MapTakeBankMessage(this IEndpointRouteBuilder api) =>
        api.MapPost("/bank-messages/{connection}", async (
                string connection, HttpContext context, BankConnections banks, RateLimits limits, KeyedHash hash, IOptions<BanksSettings> settings, BankMessageLog log,
                CancellationToken cancellationToken) =>
            {
                if (banks.FindConnection(connection) is not { } bank)
                {
                    return Problems.Problem("unknown-connection", "Payzo has no connection with this name.", StatusCodes.Status404NotFound);
                }

                RateLimit? tries = null;
                var isFalse = true; // until somebody has shown that it isn't
                try
                {
                    if (context.NetworkOf(hash) is { } network)
                    {
                        // Counted before anybody looks, so that many at the same moment don't get through together.
                        tries = await limits.TakeAsync($"false-bank-messages/{network}", settings.Value.MostFalseMessagesAMinute, TimeSpan.FromMinutes(1));
                        if (!tries.IsAllowed)
                        {
                            return TooMany(tries.EndsIn);
                        }
                    }

                    string message;
                    try
                    {
                        using var body = new StreamReader(context.Request.Body);
                        message = await body.ReadToEndAsync(cancellationToken);
                    }
                    catch (IOException error)
                    {
                        // It is too large, or the connection broke. That is no mistake of ours.
                        return Results.StatusCode((error as BadHttpRequestException)?.StatusCode ?? StatusCodes.Status400BadRequest);
                    }

                    var (outcome, wait) = await bank.TakeMessageAsync(message, cancellationToken);
                    isFalse = outcome is MessageOutcome.NotFromThisBank or MessageOutcome.WrongTime or MessageOutcome.TryAgain;
                    log.Came(connection, outcome);
                    return outcome switch
                    {
                        MessageOutcome.Taken => Results.NoContent(),
                        MessageOutcome.NotFromThisBank => Problems.Problem("not-from-this-bank", "This isn't a message that this bank has signed for Payzo."),
                        MessageOutcome.WrongTime => Problems.Problem("wrong-time", "This message is too old or from the future. Sign it again, with the same number."),
                        MessageOutcome.NumberUsed => Problems.Problem("number-used", "Another message has had this number before."),
                        MessageOutcome.TooMany => TooMany(wait),
                        _ => TryAgain(wait),
                    };
                }
                catch (Exception error) when (!cancellationToken.IsCancellationRequested)
                {
                    // Whatever it was: nobody has kept the message, so the bank mustn't believe that we have it.
                    isFalse = false;
                    log.Failed(connection, error);
                    return TryAgain(InAMoment);
                }
                finally
                {
                    if (tries is { IsAllowed: true } && !isFalse)
                    {
                        await limits.GiveBackAsync(tries);
                    }
                }

                IResult TooMany(TimeSpan wait) => Problems.TooMany(context, "too-many-messages", "There were too many messages in this minute.", wait);

                IResult TryAgain(TimeSpan wait) =>
                    Problems.TooMany(context, "try-again", "Payzo can't check or keep this message now.", wait, StatusCodes.Status503ServiceUnavailable);
            })
            .Accepts<string>("application/jwt")
            .WithMetadata(new RequestSizeLimitAttribute(LargestMessage))
            .AllowAnonymous()
            .ExcludeFromDescription();
}
