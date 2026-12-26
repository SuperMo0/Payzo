using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Payments.Activity;

/// <summary>Money that came to this person, is on its way to them, or went back. Open apps ask for it all the time, so it has only what they say about it.</summary>
/// <param name="Direction">Whether somebody sent it to this person. Otherwise it is their own, and came back.</param>
/// <param name="Person">The full name of the other person.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="ChangedAt">When its state last changed.</param>
internal sealed record ArrivalResponse(Guid Id, PaymentState State, PaymentDirection Direction, string Person, long Amount, string Currency, DateTimeOffset ChangedAt)
{
    /// <summary>Never a name, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} {State}";
}

/// <param name="Arrivals">What changed last comes first.</param>
internal sealed record ArrivalsResponse(IReadOnlyList<ArrivalResponse> Arrivals);

/// <summary>How an open app hears that money has arrived (ADR 0011).</summary>
internal static class GetArrivals
{
    private const int LastFew = 5;

    /// <summary>
    /// The index for this has the same condition (<see cref="PaymentRecord.Configuration"/>), so it stays quick for somebody with many
    /// payments. No filter for the customer: the database shows only their own records.
    /// </summary>
    public static IQueryable<PaymentRecord> LastArrivals(this PaymentsDbContext database, int most) =>
        database.Records.AsNoTracking()
            .Where(record => record.State == PaymentState.Returned
                || (record.IsIncoming && (record.State == PaymentState.Settled || record.State == PaymentState.Completed)))
            .OrderByDescending(record => record.ChangedAt)
            .Take(most);

    public static void MapGetArrivals(this IEndpointRouteBuilder api) =>
        api.MapGet("/arrivals", async ([Range(1, 20)] int? limit, PaymentsDbContext database, Records records, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var found = await database.LastArrivals(limit ?? LastFew).ToListAsync(cancellationToken);
                return TypedResults.Ok(new ArrivalsResponse([.. records.Open(found).Select(open => new ArrivalResponse(
                    open.Row.PaymentId, open.Row.State, open.Row.IsIncoming ? PaymentDirection.In : PaymentDirection.Out, open.Person, open.Row.Amount, open.Row.Currency,
                    open.Row.ChangedAt))]));
            })
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getArrivals")
            .WithTags("Payments")
            .WithSummary("The last few payments that came to the person, are on their way to them or went back, what changed last first. An open app asks this every few seconds.");
}
