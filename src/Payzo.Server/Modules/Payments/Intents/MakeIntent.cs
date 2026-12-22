using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Recipients;
using Payzo.Server.Modules.Payments.Repeats;

namespace Payzo.Server.Modules.Payments.Intents;

/// <param name="FromAccountId">The linked account to pay from.</param>
/// <param name="Phone">Whom to pay, as people type it.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Note">What it is for. Both people see it, and the banks don't.</param>
internal sealed record MakeIntentRequest(
    Guid FromAccountId,
    [property: Required, MaxLength(50)] string Phone,
    [property: Range(1, MakeIntentRequest.MostEver)] long Amount,
    [property: MaxLength(140), PlainText] string? Note)
{
    /// <summary>The largest whole number that every program reads right (RFC 8259, section 6). The limits come with #37.</summary>
    public const long MostEver = 9_007_199_254_740_991;
}

/// <summary>What the person sees before they approve.</summary>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Fee">What the payer pays on top, in hundredths. Zero is free.</param>
/// <param name="Recipient">The full name, as the person's bank has it.</param>
/// <param name="ExpiresAt">After this it can't be approved any more.</param>
/// <param name="PaymentId">The payment, once this is approved.</param>
/// <param name="SamePayment">
/// Another payment of the same amount to the same person that isn't finished. While it is sending or checking, the app
/// doesn't let them pay again. If it is settled, the app asks first.
/// </param>
internal sealed record IntentResponse(
    Guid Id, long Amount, string Currency, long Fee, string Recipient, IntentAccount From, string? Note, DateTimeOffset ExpiresAt, Guid? PaymentId,
    SamePayment? SamePayment);

/// <param name="Bank">The bank's name, in the language that was asked for.</param>
/// <param name="Ending">The last four digits of the account number.</param>
internal sealed record IntentAccount(string Bank, string Ending);

internal sealed record SamePayment(Guid Id, PaymentState State);

internal static class MakeIntent
{
    public static void MapMakeIntent(this IEndpointRouteBuilder api) =>
        api.MapPost("/payment-intents", async (
                MakeIntentRequest request, [FromHeader(Name = Turns.Header)] string? idempotencyKey, HttpContext context, Turns turns, IApprovals approvals,
                IPaymentAccounts accounts, RecipientSearch search, IntentStore intents, CancellationToken cancellationToken) =>
            {
                await using var turn = await turns.TakeAsync(idempotencyKey, "make-intent", request, cancellationToken);
                if (!turn.IsFirst(out var repeated))
                {
                    return repeated;
                }

                if (await approvals.WhyNoPaymentAsync(cancellationToken) is { } locked)
                {
                    return locked;
                }

                if (await accounts.FindOwnAsync(request.FromAccountId, cancellationToken) is not { } from)
                {
                    return await accounts.HasAnyAsync(cancellationToken) ? PaymentProblems.UnknownAccount : PaymentProblems.NoLinkedAccount;
                }

                var found = await search.FindAsync(request.Phone, context, cancellationToken);
                return found.IsFound(out var recipient, out var refusal)
                    ? await intents.MakeAsync(new(from, recipient, request.Amount, string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()), turn, cancellationToken)
                    : refusal;
            })
            .Produces<IntentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("makePaymentIntent")
            .WithTags("Payments")
            .WithSummary("Prepares a payment, and says whom it would go to. Nothing moves before the person approves it, within two minutes.");
}
