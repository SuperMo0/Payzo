using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Payments.Activity;

/// <param name="Payments">The newest first.</param>
/// <param name="Older">Asks for the ones before these. Null if there are none.</param>
internal sealed record PaymentsResponse(IReadOnlyList<PaymentResponse> Payments, Guid? Older);

internal static class GetPayments
{
    private const int InOnePage = 30;

    public static void MapGetPayments(this IEndpointRouteBuilder api)
    {
        // No filter for the customer: the database shows only their own records.
        api.MapGet("/payments", async (
                [Description("What an earlier answer had in \"older\".")] Guid? before, [Range(1, 100)] int? limit, PaymentsDbContext database, Records records,
                CancellationToken cancellationToken) =>
            {
                var most = limit ?? InOnePage;
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var found = await database.Records.AsNoTracking()
                    .Where(record => before == null || record.Id < before)
                    .OrderByDescending(record => record.Id)
                    .Take(most + 1)
                    .ToListAsync(cancellationToken);
                return TypedResults.Ok(new PaymentsResponse([.. found.Take(most).Select(records.ToResponse)], found.Count > most ? found[most - 1].Id : null));
            })
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getPayments")
            .WithTags("Payments")
            .WithSummary("Everything that the person has paid and received, the newest first.");

        api.MapGet("/payments/{id:guid}", async (Guid id, PaymentsDbContext database, Records records, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                return await database.Records.AsNoTracking().SingleOrDefaultAsync(record => record.PaymentId == id, cancellationToken) is { } record
                    ? Results.Ok(records.ToResponse(record))
                    : PaymentProblems.UnknownPayment;
            })
            .Produces<PaymentResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("getPayment")
            .WithTags("Payments")
            .WithSummary("How one payment stands now. The app asks this again while it is on its way.");
    }
}
