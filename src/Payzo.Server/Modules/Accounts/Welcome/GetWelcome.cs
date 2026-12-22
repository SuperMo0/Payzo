using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Payzo.Server.Modules.Accounts.Welcome;

/// <summary>The message shown when the app opens.</summary>
/// <param name="Message">Ready to show, in the language the app asked for, or else in Arabic.</param>
internal sealed record WelcomeResponse(string Message);

internal static class GetWelcome
{
    public static void MapGetWelcome(this IEndpointRouteBuilder api) =>
        api.MapGet("/welcome", HandleAsync)
            .WithName("getWelcome")
            .WithTags("Accounts")
            .WithSummary("The message shown when the app opens.");

    private static async Task<Ok<WelcomeResponse>> HandleAsync(
        [FromHeader(Name = "Accept-Language")] string? languages,
        AccountsDbContext database,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        response.Headers.Vary = HeaderNames.AcceptLanguage;

        var language = PreferredLanguage(languages);
        var message = await database.WelcomeMessages
            .Where(welcome => welcome.Language == language)
            .Select(welcome => welcome.Message)
            .SingleAsync(cancellationToken);
        return TypedResults.Ok(new WelcomeResponse(message));
    }

    /// <summary>The first language Payzo speaks in a header such as <c>en-GB,en;q=0.9,ar;q=0.8</c>.</summary>
    private static string PreferredLanguage(string? languages)
    {
        if (!StringWithQualityHeaderValue.TryParseList([languages ?? ""], out var wanted))
        {
            return WelcomeMessage.Arabic;
        }

        return wanted
            .OrderByDescending(language => language.Quality ?? 1)
            .Select(language => language.Value.Value?.Split('-')[0].ToLowerInvariant())
            .FirstOrDefault(language => language is WelcomeMessage.Arabic or WelcomeMessage.English)
            ?? WelcomeMessage.Arabic;
    }
}
