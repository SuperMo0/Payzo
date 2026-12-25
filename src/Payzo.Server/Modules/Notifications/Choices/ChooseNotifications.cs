using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Notifications.Emails;
using Payzo.Server.Modules.Notifications.Phones;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Choices;

/// <summary>What a customer gets, and what a phone needs to switch it on.</summary>
/// <param name="MoneyReceived">Whether they hear of money that comes to them.</param>
/// <param name="MoneyReturned">Whether they hear of money that they sent and that came back.</param>
/// <param name="IsOnHere">Whether this phone gets notifications. If not, the app leaves it at that until the person switches them on: also if the browser still has a subscription, which it then ends.</param>
/// <param name="PushKey">What the browser needs as <c>applicationServerKey</c>.</param>
/// <param name="Language">What Payzo writes to them in. If the app shows another one, it says so (<c>PUT /notifications/language</c>): it may not have got through before.</param>
/// <param name="Email">Where their receipts go. Null if they have confirmed no address.</param>
/// <param name="NewEmail">An address that waits for its code. It takes the place of the other one as soon as the code is typed. Null if there is none.</param>
internal sealed record NotificationsResponse(
    bool MoneyReceived, bool MoneyReturned, bool IsOnHere, string PushKey, MessageLanguage Language, EmailResponse? Email, NewEmailResponse? NewEmail);

/// <param name="Address">The whole address: it is the person's own.</param>
/// <param name="GetsReceipts">Whether receipts go there.</param>
/// <param name="TakesMail">False if there is no such mailbox any more. Then nothing goes there until the person confirms it again or takes another one.</param>
internal sealed record EmailResponse(string Address, bool GetsReceipts, bool TakesMail)
{
    /// <summary>Never the address, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <param name="Address">The address that the person has typed.</param>
/// <param name="Code">What became of the code. While it is on its way, the app asks again every few seconds, and already has the field for the code: the email can be there before this says so.</param>
/// <param name="AskAgainInSeconds">How long until they can ask for another code: a minute, or until the next day if that was the last one of today. No time of day, because the clock of a phone can be wrong.</param>
internal sealed record NewEmailResponse(string Address, EmailCodeState Code, int AskAgainInSeconds)
{
    public override string ToString() => $"**** {Code}";
}

internal enum EmailCodeState
{
    OnItsWay,

    /// <summary>As far as anybody can know. The app says: "Nothing there? Look among unwanted mail, or try again tomorrow." An address gets only so many codes a day.</summary>
    Sent,

    /// <summary>It is too old, or there were too many tries. The person needs another one.</summary>
    Over,

    /// <summary>It couldn't be sent, and nobody tries it any more. Later, or with another address, it can work.</summary>
    NotSent,

    /// <summary>There is no such mailbox.</summary>
    Refused,
}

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
                NotificationsDbContext database, CurrentCustomer customer, ICurrentPhone phone, NotifiedPhones phones, PushKeys keys, EmailAddresses emails,
                CancellationToken cancellationToken) =>
            {
                var isOnHere = await phones.HasAsync(phone.Id, cancellationToken);
                var (email, newEmail) = await emails.FindAsync(cancellationToken);
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var choice = await database.FindChoiceAsync(customer.Id, cancellationToken);
                return TypedResults.Ok(new NotificationsResponse(choice.MoneyReceived, choice.MoneyReturned, isOnHere, keys.Newest,
                    choice.Language == RequestLanguage.English ? MessageLanguage.En : MessageLanguage.Ar, email, newEmail));
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getNotifications")
            .WithTags("Notifications")
            .WithSummary("What the person hears of, what this phone needs to switch notifications on, and where receipts go by email.")
            .WithDescription(
                """
                `newEmail.code` says what became of the code for a new address. Offer the field for it at once, also while this is `onItsWay`: everybody hears that for the first ten seconds, and the email can be there before.
                Ask again every few seconds until it says something else.
                `sent` doesn't promise that an email arrives. An address gets only so many codes a day, and nobody hears when others have used them up.
                So say beside the field: "Nothing there? Look among unwanted mail, or try again tomorrow."
                """);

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
