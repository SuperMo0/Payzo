using System.Text.Json.Serialization;

namespace Payzo.Server.Modules.Notifications.Emails;

internal sealed record SwitchReceiptsRequest([property: JsonRequired] bool IsOn);

/// <summary>
/// Switching receipts off and taking the address away. Neither needs a proof: somebody with an open phone learns nothing by it, and the
/// payments stay in the app.
/// </summary>
internal static class ChangeEmail
{
    public static void MapChangeEmail(this IEndpointRouteBuilder api)
    {
        api.MapPut("/notifications/email/receipts", async (SwitchReceiptsRequest request, EmailAddresses emails, CancellationToken cancellationToken) =>
                await emails.SwitchReceiptsAsync(request.IsOn, cancellationToken) ? Results.NoContent() : NotificationProblems.NoEmail)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("switchReceiptsByEmail")
            .WithTags("Notifications")
            .WithSummary("Switches receipts by email on or off. They are on as soon as an address is confirmed.");

        api.MapDelete("/notifications/email", async (EmailAddresses emails, CancellationToken cancellationToken) =>
            {
                await emails.RemoveAsync(cancellationToken);
                return TypedResults.NoContent();
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("removeEmail")
            .WithTags("Notifications")
            .WithSummary("Forgets the person's email address, and also a new one that waits for its code.");

        api.MapDelete("/notifications/email/new", async (EmailAddresses emails, CancellationToken cancellationToken) =>
            {
                await emails.RemoveNewAsync(cancellationToken);
                return TypedResults.NoContent();
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("removeNewEmail")
            .WithTags("Notifications")
            .WithSummary("Forgets only the new address that waits for its code. Receipts go on to the one in use, if there is one.");
    }
}
