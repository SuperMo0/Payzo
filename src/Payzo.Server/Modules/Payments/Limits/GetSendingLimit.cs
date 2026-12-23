namespace Payzo.Server.Modules.Payments.Limits;

internal static class GetSendingLimit
{
    /// <summary>For the screen where somebody types an amount. Whoever has prepared a payment finds the same in its intent.</summary>
    public static void MapGetSendingLimit(this IEndpointRouteBuilder api) =>
        api.MapGet("/sending-limit", async (PaymentsDbContext database, SendingLimits limits, TimeProvider time, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                return TypedResults.Ok(await limits.FindAsync(time.GetUtcNow(), nameIsChecked: true, cancellationToken));
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getSendingLimit")
            .WithTags("Payments")
            .WithSummary("How much the person can still send today and this month, from all their accounts together.");
}
