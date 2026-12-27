using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Limits;
using Payzo.Server.Modules.Payments.QrCodes;
using Payzo.Server.Modules.Payments.Recipients;
using Payzo.Server.Modules.Payments.Repeats;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments.Intents;

/// <param name="FromAccountId">The linked account to pay from.</param>
/// <param name="Phone">Whom to pay, as people type it.</param>
/// <param name="SamePersonAs">
/// Instead of a phone number: an earlier payment of this person, whose recipient gets this one too (<c>GET /recipients</c>).
/// </param>
/// <param name="Code">Instead of a phone number: the text of the QR code that this person has scanned.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Note">What it is for. Both people see it, and the banks don't.</param>
internal sealed record MakeIntentRequest(
    [property: JsonRequired] Guid FromAccountId,
    [property: MaxLength(50)] string? Phone,
    Guid? SamePersonAs,
    // Without a code this looks as it did before there were any. So a request that was sent once before a release, and again after it,
    // still counts as the same one (Turns).
    [property: MaxLength(EmvQrCode.Longest), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code,
    [property: Range(1, MakeIntentRequest.MostEver)] long Amount,
    [property: MaxLength(80), PlainText] string? Note) : IValidatableObject
{
    /// <summary>The largest whole number that every program reads right (RFC 8259, section 6). How much somebody can really send, <see cref="SendingLimits"/> says.</summary>
    public const long MostEver = 9_007_199_254_740_991;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        ((object?[])[Phone, SamePersonAs, Code]).Count(way => way is not null) != 1
            ? [new("Say whom to pay in one way: with a phone number, an earlier payment or a code.", [nameof(Phone), nameof(SamePersonAs), nameof(Code)])] : [];

    /// <summary>Never the number, the code or the note, so they can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <summary>What the person sees before they approve.</summary>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Fee">What the payer pays on top, in hundredths. Zero is free.</param>
/// <param name="Recipient">The full name, as the person's bank has it.</param>
/// <param name="ExpiresAt">After this it can't be approved any more.</param>
/// <param name="PaymentId">The payment, once this is approved.</param>
/// <param name="SamePayment">Another payment of the same amount to the same person, if the app has to say something about it.</param>
/// <param name="SendingLimit">How much the person can send to this recipient now. This payment counts from when it is approved.</param>
internal sealed record IntentResponse(
    Guid Id, long Amount, string Currency, long Fee, string Recipient, IntentAccount From, string? Note, DateTimeOffset ExpiresAt, Guid? PaymentId,
    SamePayment? SamePayment, SendingLimit SendingLimit)
{
    /// <summary>Never the name or the note, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id}";
}

/// <param name="Payment">The one from before, as it stands in Activity.</param>
/// <param name="MayPayAgain">
/// False while the first one is sending or checking: they could pay twice, so the server refuses this one too. True if it has
/// left the bank, or has arrived a moment ago. Then the app asks whether they mean it.
/// </param>
/// <param name="WasPaidSince">
/// Whether that one was approved after this one was prepared, so that nobody was asked about it. Once <paramref name="MayPayAgain"/> is
/// true too, this one is refused (<see cref="PaymentProblems.SamePaymentSince"/>). Prepare it again: the new one asks.
/// </param>
internal sealed record SamePayment(PaymentResponse Payment, bool MayPayAgain, bool WasPaidSince);

/// <param name="Bank">The bank's name, in the language that was asked for.</param>
/// <param name="Ending">The last four digits of the account number.</param>
internal sealed record IntentAccount(string Bank, string Ending);

internal static class MakeIntent
{
    public static void MapMakeIntent(this IEndpointRouteBuilder api) =>
        api.MapPost("/payment-intents", async (
                MakeIntentRequest request, [FromHeader(Name = Turns.Header)] string? idempotencyKey, HttpContext context, Turns turns, IApprovals approvals,
                IPaymentAccounts accounts, IBankPayments banks, RecipientSearch search, IntentStore intents, CurrentCustomer customer, ICurrentPhone phone, RateLimits limits,
                IOptions<PaymentsSettings> settings,
                CancellationToken cancellationToken) =>
            {
                await using var turn = await turns.TakeAsync(idempotencyKey, "make-intent", request, cancellationToken);
                if (!turn.IsFirst(out var repeated))
                {
                    return repeated;
                }

                // The phone's own limit first: what is too many there must not count for the person's other phones.
                foreach (var (name, whose, most) in ((string, Guid, int)[])
                    [("payment-intents", phone.Id, settings.Value.MostIntentsAnHour), ("payment-intents-on-all-phones", customer.Id, settings.Value.MostIntentsAnHourOnAllPhones)])
                {
                    var limit = await limits.TakeAsync($"{name}:{whose}", most, TimeSpan.FromHours(1));
                    limit.TellSignedInPerson(context, name);
                    if (!limit.IsAllowed)
                    {
                        return PaymentProblems.TooManyIntents(context, limit.EndsIn);
                    }
                }

                if (await approvals.WhyNoPaymentAsync(cancellationToken) is { } locked)
                {
                    return locked;
                }

                if (await accounts.FindOwnAsync(request.FromAccountId, cancellationToken) is not { } from)
                {
                    return await accounts.HasAnyAsync(cancellationToken) ? PaymentProblems.UnknownAccount : PaymentProblems.NoLinkedAccount;
                }

                if (!banks.IsFitForPayments(from.Bank))
                {
                    return PaymentProblems.BankWithoutPayments;
                }

                var found = request.SamePersonAs is { } earlier
                    ? await search.FindAgainAsync(earlier, cancellationToken)
                    : request.Code is { } code ? await search.FindByCodeAsync(code, context, cancellationToken)
                    : await search.FindAsync(request.Phone!, context, cancellationToken);
                return found.IsFound(out var recipient, out var refusal)
                    ? await intents.MakeAsync(new(from, recipient, request.Amount, string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()), turn, cancellationToken)
                    : refusal;
            })
            .Produces<IntentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<PaymentProblem>(StatusCodes.Status409Conflict, "application/problem+json")
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("makePaymentIntent")
            .WithTags("Payments")
            .WithSummary("Prepares a payment, and says whom it would go to. Nothing moves before the person approves it, within two minutes.");
}
