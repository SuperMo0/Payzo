using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Accounts.Welcome;

/// <summary>The message shown when the app opens.</summary>
/// <param name="Message">Ready to show, in Arabic.</param>
internal sealed record WelcomeResponse(string Message);

internal static class GetWelcome
{
    public static void MapGetWelcome(this IEndpointRouteBuilder api) =>
        api.MapGet("/welcome", HandleAsync)
            .WithName("getWelcome")
            .WithTags("Accounts")
            .WithSummary("The message shown when the app opens.");

    private static async Task<Ok<WelcomeResponse>> HandleAsync(AccountsDbContext database, CancellationToken cancellationToken)
    {
        var message = await database.WelcomeMessages
            .Where(welcome => welcome.Language == WelcomeMessage.Arabic)
            .Select(welcome => welcome.Message)
            .SingleAsync(cancellationToken);
        return TypedResults.Ok(new WelcomeResponse(message));
    }
}
