using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Payments.Activity;

/// <param name="Payments">The newest first.</param>
/// <param name="Older">Asks for the ones before these. Null if there are none.</param>
internal sealed record PaymentsResponse(IReadOnlyList<PaymentResponse> Payments, Guid? Older);

internal sealed record LatestPaymentsResponse(IReadOnlyList<PaymentResponse> Payments);

internal static class GetPayments
{
    private const int InOnePage = 30;
    private const int OnHome = 5;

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
                return TypedResults.Ok(new PaymentsResponse(
                    await records.ToResponsesAsync([.. found.Take(most)], cancellationToken), found.Count > most ? found[most - 1].Id : null));
            })
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getPayments")
            .WithTags("Payments")
            .WithSummary("Everything that the person has paid and received, the newest first.");

        api.MapGet("/payments/latest", async ([Range(1, 20)] int? limit, PaymentsDbContext database, Records records, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var latest = await database.Records.AsNoTracking()
                    .OrderByDescending(record => record.State == PaymentState.Sending || record.State == PaymentState.Checking).ThenByDescending(record => record.Id)
                    .Take(limit ?? OnHome)
                    .ToListAsync(cancellationToken);
                return TypedResults.Ok(new LatestPaymentsResponse(await records.ToResponsesAsync(latest, cancellationToken)));
            })
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getLatestPayments")
            .WithTags("Payments")
            .WithSummary("A few payments for the first page: those without an answer from the bank on top, and then the newest.");

        api.MapGet("/payments/{id:guid}", async (Guid id, PaymentsDbContext database, Records records, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                return await database.Records.AsNoTracking().SingleOrDefaultAsync(record => record.PaymentId == id, cancellationToken) is { } record
                    ? Results.Ok((await records.ToResponsesAsync([record], cancellationToken))[0])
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
