using BankGateway.CoreSystem;
using BankGateway.Linking;
using BankGateway.Settings;
using BankMessages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace BankGateway.Messages;

internal static partial class AccountNameEndpoint
{
    private const string Jwt = "application/jwt";

    /// <summary>
    /// A partner asks whose account a number is, for somebody who wants to pay into it. It does so with a token of its own: the payer can have their
    /// account at another bank, and the owner has perhaps never heard of the partner. So the answer is a name and nothing else about the account.
    /// </summary>
    public static void MapAccountName(this IEndpointRouteBuilder app) =>
        app.MapPost("/account-name", async (
                HttpContext context, PartnerMessages messages, IOptions<GatewaySettings> settings, TimeProvider time, ILogger<PartnerMessages> logger,
                CancellationToken cancellationToken) =>
            {
                using var reader = new StreamReader(context.Request.Body);
                var signed = await reader.ReadToEndAsync(cancellationToken);
                var partner = settings.Value.FindPartner(context.User.GetClaim(Claims.ClientId));
                try
                {
                    return Results.Text(
                        await messages.AnswerAsync(partner, PartnerPermissions.AccountName, signed, IsoMessages.NameQuestion, IsoMessages.NameAnswer, AnswerAsync, cancellationToken), Jwt);
                }
                catch (BadMessageException error)
                {
                    return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
                }
                catch (UnreadableKeysException error)
                {
                    return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                async Task<string> AnswerAsync(OpenedMessage asked)
                {
                    var question = AccountNameMessages.ReadQuestion(asked.Text);
                    var bank = settings.Value.FindBank(question.Bank) ?? throw new BadMessageException("It names no bank of this gateway.");
                    var answer = await context.RequestServices.GetRequiredKeyedService<ICoreSystem>(bank.Id).FindNameAsync(question.AccountNumber, cancellationToken).ContinueWith(one => one.IsFaulted ? new NameAnswer(NameOutcome.NoSuchAccount) : one.Result, TaskScheduler.Default);
                    logger.NameAsked(partner.Id, bank.Id, answer.Outcome);
                    return AccountNameMessages.WriteAnswer(question, answer, time.GetUtcNow());
                }
            })
            .Accepts<string>(Jwt)
            .RequireAuthorization(LinkedPersonEndpoints.Allows(PartnerPermissions.AccountName, OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme));

    [LoggerMessage(LogLevel.Information, "Partner {Partner} asked whose account a number is at {Bank}, with its own token: {Outcome}")]
    private static partial void NameAsked(this ILogger logger, string partner, string bank, NameOutcome outcome);
}
