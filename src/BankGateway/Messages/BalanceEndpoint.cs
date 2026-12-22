using BankGateway.Linking;
using BankGateway.Settings;
using BankMessages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace BankGateway.Messages;

internal static class BalanceEndpoint
{
    private const string Jwt = "application/jwt";

    /// <summary>
    /// A partner asks what is in the account behind its token. The question names the account too, and has to name the
    /// right one, so a partner that mixes up two customers notices.
    /// </summary>
    public static void MapBalance(this IEndpointRouteBuilder app) =>
        app.MapPost("/balance", async (HttpContext context, PartnerMessages messages, IOptions<GatewaySettings> settings, TimeProvider time, CancellationToken cancellationToken) =>
            {
                using var reader = new StreamReader(context.Request.Body);
                var question = await reader.ReadToEndAsync(cancellationToken);
                var at = LinkAtBank.Of(context.User, settings.Value);
                var core = at.CoreSystem(context.RequestServices);
                if (await core.FindPersonAsync(at.Link, cancellationToken) is not { } person)
                {
                    return Results.Forbid(authenticationSchemes: [OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme]);
                }

                try
                {
                    var partner = settings.Value.FindPartner(context.User.GetClaim(Claims.ClientId));
                    var answer = await messages.AnswerAsync(partner, at, question, IsoMessages.BalanceQuestion, IsoMessages.BalanceAnswer, AnswerAsync, cancellationToken);
                    return Results.Text(answer, Jwt);
                }
                catch (BadMessageException error)
                {
                    return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
                }
                catch (HttpRequestException)
                {
                    return Results.Problem("The keys that check your signature can't be read at your address.", statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                async Task<string> AnswerAsync(string text)
                {
                    var (id, account) = BalanceMessages.ReadQuestion(text);
                    return account == person.AccountNumber && await core.ReadBalanceAsync(at.Link, cancellationToken) is { } balance
                        ? BalanceMessages.WriteAnswer(id, account, balance, time.GetUtcNow())
                        : throw new BadMessageException("It is about another account than the token.");
                }
            })
            .Accepts<string>(Jwt)
            .RequireAuthorization(LinkedPersonEndpoints.Allows(LinkPermissions.Account, OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme));
}
