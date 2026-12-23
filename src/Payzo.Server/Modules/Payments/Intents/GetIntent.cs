namespace Payzo.Server.Modules.Payments.Intents;

internal static class GetIntent
{
    /// <summary>For an app that was closed or locked in between. It keeps nothing of a payment on the phone.</summary>
    public static void MapGetIntent(this IEndpointRouteBuilder api) =>
        api.MapGet("/payment-intents/{id:guid}", async (Guid id, IntentStore intents, CancellationToken cancellationToken) =>
                await intents.FindAsync(id, cancellationToken) is { } intent ? Results.Ok(intents.ToResponse(intent)) : PaymentProblems.UnknownIntent)
            .Produces<IntentResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("getPaymentIntent")
            .WithTags("Payments")
            .WithSummary("A payment that the person has prepared, and whether it was approved.");
}
