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

/// <summary>
/// A partner orders a payment with the token of a person, and asks how it stands with a token of its own. Neither token opens
/// the other door.
/// </summary>
internal static partial class PaymentEndpoints
{
    private const string Jwt = "application/jwt";

    public static void MapPayments(this IEndpointRouteBuilder app)
    {
        app.MapPost("/payments", async (
                HttpContext context, PartnerMessages messages, PaymentOrders orders, IOptions<GatewaySettings> settings, TimeProvider time,
                ILogger<PaymentOrders> logger, CancellationToken cancellationToken) =>
            {
                var partner = settings.Value.FindPartner(context.User.GetClaim(Claims.ClientId));
                var at = LinkAtBank.Of(context.User, settings.Value);
                var core = at.CoreSystem(context.RequestServices);
                var person = await core.FindPersonAsync(at.Link, cancellationToken);
                try
                {
                    return Results.Text(
                        await messages.AnswerAsync(
                            partner, at.Link, await ReadBodyAsync(context, cancellationToken), IsoMessages.PaymentOrder, IsoMessages.PaymentStatus, TakeAsync, cancellationToken),
                        Jwt);
                }
                catch (LinkEndedException)
                {
                    return Results.Forbid(authenticationSchemes: [OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme]);
                }
                catch (BadMessageException error)
                {
                    return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
                }
                catch (UnreadableKeysException error)
                {
                    return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                async Task<string> TakeAsync(OpenedMessage order)
                {
                    var payment = PaymentMessages.ReadOrder(order.Text);
                    // The message names the account too, so a partner that mixes up two customers notices.
                    if (payment.FromBank != at.Bank.Id || (person is not null && payment.FromAccount != person.AccountNumber))
                    {
                        throw new BadMessageException("It is about another account than the token.");
                    }

                    var standing = await orders.TakeAsync(partner.Id, payment, person is null ? null : at, core, order.CountsUntil, isTold: partner.MessagesAddress is not null, cancellationToken)
                        ?? throw new LinkEndedException();
                    logger.PaymentTaken(partner.Id, at.Bank.Id, payment.Uetr, standing.Status, standing.Reason);
                    return PaymentMessages.WriteStatus(standing.Payment, standing.Status!, standing.Reason, time.GetUtcNow());
                }
            })
            .Accepts<string>(Jwt)
            .RequireAuthorization(LinkedPersonEndpoints.Allows(LinkPermissions.Payments, OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme));

        app.MapPost("/payment-status", async (
                HttpContext context, PartnerMessages messages, PaymentOrders orders, IOptions<GatewaySettings> settings, TimeProvider time,
                ILogger<PaymentOrders> logger, CancellationToken cancellationToken) =>
            {
                var partner = settings.Value.FindPartner(context.User.GetClaim(Claims.ClientId));
                try
                {
                    return Results.Text(
                        await messages.AnswerAsync(
                            partner, PartnerPermissions.PaymentStatus, await ReadBodyAsync(context, cancellationToken), PaymentQuestion.Kind, PaymentAnswer.Kind, AnswerAsync, cancellationToken),
                        Jwt);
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
                    var question = PaymentQuestion.Read(asked.Text);
                    var standing = await orders.FindAsync(
                        partner.Id, question, bank => context.RequestServices.GetRequiredKeyedService<ICoreSystem>(bank), cancellationToken);
                    logger.PaymentAsked(partner.Id, question.Uetr, standing is not null, standing?.Status);
                    var now = time.GetUtcNow();
                    return (standing is null
                        ? new PaymentAnswer(IsKnown: false, Status: null, Lines: null)
                        : new(
                            IsKnown: true,
                            standing.Status is null ? null : PaymentMessages.WriteStatus(standing.Payment, standing.Status, standing.Reason, now),
                            PaymentMessages.WriteLines(question.Bank, standing.Payment, standing.Booking, now))).Write();
                }
            })
            .Accepts<string>(Jwt)
            .RequireAuthorization(LinkedPersonEndpoints.Allows(PartnerPermissions.PaymentStatus, OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme));
    }

    private static async Task<string> ReadBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(context.Request.Body);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    [LoggerMessage(LogLevel.Information, "Partner {Partner} ordered payment {Uetr} at {Bank}, with the token of a person: {Status} {Reason}")]
    private static partial void PaymentTaken(this ILogger logger, string partner, string bank, Guid uetr, string? status, string? reason);

    [LoggerMessage(LogLevel.Information, "Partner {Partner} asked about payment {Uetr}, with its own token. Known: {IsKnown}. {Status}")]
    private static partial void PaymentAsked(this ILogger logger, string partner, Guid uetr, bool isKnown, string? status);

    /// <summary>The person has taken the permission back, and this payment is new.</summary>
    private sealed class LinkEndedException : Exception;
}
