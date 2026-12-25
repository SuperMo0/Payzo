using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Notifications.Phones;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Choices;

/// <summary>What a customer gets, and what a phone needs to switch it on.</summary>
/// <param name="MoneyReceived">Whether they hear of money that comes to them.</param>
/// <param name="MoneyReturned">Whether they hear of money that they sent and that came back.</param>
/// <param name="IsOnHere">Whether this phone gets notifications. If not, the app leaves it at that until the person switches them on: also if the browser still has a subscription, which it then ends.</param>
/// <param name="PushKey">What the browser needs as <c>applicationServerKey</c>.</param>
internal sealed record NotificationsResponse(bool MoneyReceived, bool MoneyReturned, bool IsOnHere, string PushKey);

/// <param name="MoneyReceived">Money that comes to them: that it is on its way, that it is there, or that it went back.</param>
/// <param name="MoneyReturned">Money that they sent and that came back.</param>
internal sealed record ChooseNotificationsRequest([property: JsonRequired] bool MoneyReceived, [property: JsonRequired] bool MoneyReturned);

/// <summary>What Payzo writes to people in.</summary>
internal enum MessageLanguage
{
    Ar,
    En,
}

internal sealed record ChooseLanguageRequest([property: JsonRequired] MessageLanguage Language);

internal static class ChooseNotifications
{
    public static void MapChooseNotifications(this IEndpointRouteBuilder api)
    {
        api.MapGet("/notifications", async (
                NotificationsDbContext database, CurrentCustomer customer, ICurrentPhone phone, NotifiedPhones phones, PushKeys keys, CancellationToken cancellationToken) =>
            {
                var isOnHere = await phones.HasAsync(phone.Id, cancellationToken);
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var choice = await database.FindChoiceAsync(customer.Id, cancellationToken);
                return TypedResults.Ok(new NotificationsResponse(choice.MoneyReceived, choice.MoneyReturned, isOnHere, keys.Newest));
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getNotifications")
            .WithTags("Notifications")
            .WithSummary("What the person hears of, and what this phone needs to switch notifications on.");

        api.MapPut("/notifications", async (ChooseNotificationsRequest request, NotificationsDbContext database, CurrentCustomer customer, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                await database.Database.ExecuteSqlAsync(
                    $"""
                    insert into notifications.choices (customer_id, language, money_received, money_returned)
                    values ({customer.Id}, {RequestLanguage.Current}, {request.MoneyReceived}, {request.MoneyReturned})
                    on conflict (customer_id) do update set money_received = excluded.money_received, money_returned = excluded.money_returned
                    """,
                    cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return TypedResults.NoContent();
            })
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("chooseNotifications")
            .WithTags("Notifications")
            .WithSummary("Says what the person wants to hear of, on all their phones.");

        api.MapPut("/notifications/language", async (ChooseLanguageRequest request, NotificationsDbContext database, CurrentCustomer customer, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                await database.SetLanguageAsync(customer.Id, request.Language == MessageLanguage.En ? RequestLanguage.English : RequestLanguage.Arabic, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return TypedResults.NoContent();
            })
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("chooseMessageLanguage")
            .WithTags("Notifications")
            .WithSummary("Says in which language Payzo writes to the person. The app sends it whenever they switch its language.");
    }

    /// <summary>In the current transaction. Whoever never chose anything gets everything, in Arabic.</summary>
    public static async Task<Choice> FindChoiceAsync(this NotificationsDbContext database, Guid customer, CancellationToken cancellationToken) =>
        await database.Choices.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new Choice { CustomerId = customer };

    /// <summary>In the current transaction.</summary>
    public static Task SetLanguageAsync(this NotificationsDbContext database, Guid customer, string language, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync(
            $"""
            insert into notifications.choices (customer_id, language) values ({customer}, {language})
            on conflict (customer_id) do update set language = excluded.language
            """,
            cancellationToken);
}
