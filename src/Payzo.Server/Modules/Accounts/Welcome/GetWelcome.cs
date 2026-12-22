using Microsoft.EntityFrameworkCore;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Welcome;

/// <summary>The message shown when the app opens.</summary>
/// <param name="Message">Ready to show, in the language the app asked for, or else in Arabic.</param>
internal sealed record WelcomeResponse(string Message);

internal static class GetWelcome
{
    public static void MapGetWelcome(this IEndpointRouteBuilder api) =>
        api.MapGet("/welcome", async (AccountsDbContext database, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var message = await database.WelcomeMessages
                    .Where(welcome => welcome.Language == RequestLanguage.Current)
                    .Select(welcome => welcome.Message)
                    .SingleAsync(cancellationToken);
                return TypedResults.Ok(new WelcomeResponse(message));
            })
            .AllowAnonymous()
            .WithName("getWelcome")
            .WithTags("Accounts")
            .WithSummary("The message shown when the app opens.");
}
