using BankMessages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace BankGateway.Messages;

internal static class MessageProblems
{
    /// <summary>
    /// Every address that takes signed messages says in the same way what is wrong. 400: this message doesn't count, however often it is sent. 503: the
    /// partner's keys can't be read now, so nobody knows whether it does, and it makes sense to send it again.
    /// </summary>
    public static RouteHandlerBuilder ExplainsBadMessages(this RouteHandlerBuilder endpoint) => endpoint.AddEndpointFilter(async (context, next) =>
    {
        try
        {
            return await next(context);
        }
        catch (BadMessageException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (UnreadableKeysException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    });
}
