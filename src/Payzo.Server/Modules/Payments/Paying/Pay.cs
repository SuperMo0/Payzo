using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Modules.Payments.Repeats;

namespace Payzo.Server.Modules.Payments.Paying;

/// <param name="IntentId">What the person saw. Amount and recipient aren't in here, so nobody can change them on the way.</param>
internal sealed record PayRequest([property: JsonRequired] Guid IntentId) : Proof;

/// <param name="IntentId">What the person sees.</param>
internal sealed record PayOptionsRequest([property: JsonRequired] Guid IntentId);

internal static class Pay
{
    /// <summary>
    /// Paying answers as soon as the payment is saved. The bank hears of it a moment later (<see cref="CarryPayments"/>), and
    /// the app asks how it stands.
    /// </summary>
    public static void MapPay(this IEndpointRouteBuilder api)
    {
        api.MapPost("/payments/options", async (
                PayOptionsRequest request, HttpContext context, IntentStore intents, IApprovals approvals, TimeProvider time, CancellationToken cancellationToken) =>
            {
                if (await intents.FindAsync(request.IntentId, cancellationToken) is not { } intent)
                {
                    return PaymentProblems.UnknownIntent;
                }

                // It says so before anybody looks at their phone in vain. Whoever has paid already is asked, because their answer was lost, and then they get their
                // payment: with a new key, a request is a new one, and shows nothing without an approval.
                return intent.PaymentId is null && time.GetUtcNow() >= intent.Intent.Row.ExpiresAt
                    ? PaymentProblems.IntentOver
                    : await approvals.AskPhoneAsync(intent.Intent.Subject, context, cancellationToken);
            })
            .Produces<PasskeyOptionsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("getPaymentOptions")
            .WithTags("Payments")
            .WithSummary("What the browser needs to approve a prepared payment with Face ID or a fingerprint. It works once, and only for this payment. Whoever asks again gets a new question, and the one before it doesn't count any more, also in another window.");

        api.MapPost("/payments", async (
                PayRequest request, [FromHeader(Name = Turns.Header)] string? idempotencyKey, HttpContext context, Turns turns, IntentStore intents, IApprovals approvals,
                IPaymentAccounts accounts, PaymentStore payments, PaymentSignal signal, TimeProvider time, CancellationToken cancellationToken) =>
            {
                await using var turn = await turns.TakeAsync(idempotencyKey, "pay", new { request.IntentId }, cancellationToken);
                if (!turn.IsFirst(out var repeated))
                {
                    return repeated;
                }

                if (await intents.FindAsync(request.IntentId, cancellationToken) is not { } intent)
                {
                    return PaymentProblems.UnknownIntent;
                }

                // It says so before anybody types a PIN in vain. Whoever has paid already hears about their payment, also later.
                if (intent.PaymentId is null && time.GetUtcNow() >= intent.Intent.Row.ExpiresAt)
                {
                    return PaymentProblems.IntentOver;
                }

                var check = await approvals.CheckAsync(request, intent.Intent.Subject, context, cancellationToken);
                if (!check.IsApproved(out var approval, out var refusal))
                {
                    return refusal;
                }

                var from = await accounts.FindOwnAsync(intent.Intent.Row.FromAccountId, cancellationToken);
                // From here on, nothing looks at the cancellation token: whoever hangs up now has paid all the same.
                var answer = await payments.SaveAsync(approval, intent.Intent, from, turn, CancellationToken.None);
                signal.Wake();
                return answer;
            })
            .Produces<PaymentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<PaymentProblem>(StatusCodes.Status409Conflict, "application/problem+json")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("pay")
            .WithTags("Payments")
            .WithSummary("Approves a prepared payment with the PIN, Face ID or a fingerprint, and sends it. Approving it again gives the same payment.")
            .WithDescription(
                """
                Nobody pays the same amount to the same person twice without having been asked.
                While a bank still has to answer about the first payment, this one is refused as `same-payment-underway`.
                If the first was approved after this one was prepared, and its money has left, this one is refused as `same-payment-since`.
                Prepare it again then: `samePayment` in the answer says what to ask.
                """);
    }
}
