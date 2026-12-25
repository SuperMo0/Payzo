using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <param name="Address">What the person typed.</param>
internal sealed record EmailOptionsRequest([property: JsonRequired, MaxLength(1000)] string Address)
{
    /// <summary>Never the address, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <param name="Address">What the person typed. The same as in the question for Face ID.</param>
internal sealed record AddEmailRequest([property: JsonRequired, MaxLength(1000)] string Address) : Proof;

/// <param name="Code">Six digits.</param>
internal sealed record CheckEmailCodeRequest([property: Required, RegularExpression("^[0-9]{6}$")] string Code);

/// <summary>
/// Somebody adds an email address, or changes it. It needs their approval: whoever finds an open phone could otherwise read from then on
/// who pays this person, and whom they pay. It counts only once the code from that mailbox was typed in.
/// </summary>
internal static class AddEmail
{
    /// <summary>Each question for Face ID is kept for five minutes, and there are as many as there are addresses.</summary>
    private const int MostQuestionsAMinute = 10;

    public static void MapAddEmail(this IEndpointRouteBuilder api)
    {
        api.MapPost("/notifications/email/options", async (
                EmailOptionsRequest request, HttpContext context, IApprovals approvals, EmailAddresses emails, RateLimits limits, CurrentCustomer customer,
                CancellationToken cancellationToken) =>
            {
                if (EmailAddress.Read(request.Address) is not { } address)
                {
                    return NotificationProblems.InvalidEmail;
                }

                var limit = await limits.TakeAsync($"email-questions/{customer.Id}", MostQuestionsAMinute, TimeSpan.FromMinutes(1));
                return limit.IsAllowed
                    ? await approvals.AskPhoneAsync(emails.ApprovalFor(address), context, cancellationToken)
                    : NotificationProblems.TooManyEmailCodes(context, limit.EndsIn);
            })
            .Produces<PasskeyOptionsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("getEmailOptions")
            .WithTags("Notifications")
            .WithSummary("What the browser needs to approve this email address with Face ID or a fingerprint. It works once, for five minutes.");

        api.MapPut("/notifications/email", async (
                AddEmailRequest request, HttpContext context, IApprovals approvals, EmailAddresses emails, CancellationToken cancellationToken) =>
            {
                // Before the proof: a slip in the address costs nobody a try with their PIN.
                if (EmailAddress.Read(request.Address) is not { } address)
                {
                    return NotificationProblems.InvalidEmail;
                }

                var check = await approvals.CheckAsync(request, emails.ApprovalFor(address), context, cancellationToken);
                if (!check.IsApproved(out var approval, out var refusal))
                {
                    approval = refusal is null ? null! : new Approval(emails.ApprovalFor(address), "");
                }

                return await emails.AddAsync(approval, address, RequestLanguage.Current, cancellationToken) is { } full
                    ? NotificationProblems.TooManyEmailCodes(context, full.EndsIn)
                    : Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("addEmail")
            .WithTags("Notifications")
            .WithSummary("Sends a code to an email address, for getting receipts there. It needs a proof. The one that is in use stays until the code is typed. GET /notifications says whether the code is on its way.");

        api.MapPost("/notifications/email/new-code", async (HttpContext context, EmailAddresses emails, CancellationToken cancellationToken) =>
                await emails.AskAgainAsync(cancellationToken) switch
                {
                    (IsWaiting: false, _) => NotificationProblems.NoNewEmail,
                    (_, { } full) => NotificationProblems.TooManyEmailCodes(context, full.EndsIn),
                    _ => Results.NoContent(),
                })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("askForNewEmailCode")
            .WithTags("Notifications")
            .WithSummary("Sends another code to the new email address, which replaces the last one. Once a minute, and a few times a day.");

        api.MapPost("/notifications/email/code/check", async (CheckEmailCodeRequest request, EmailAddresses emails, CancellationToken cancellationToken) =>
                await emails.CheckCodeAsync(request.Code, cancellationToken) switch
                {
                    CodeCheck.Right => Results.NoContent(),
                    CodeCheck.Wrong => NotificationProblems.WrongCode,
                    CodeCheck.NothingNew => NotificationProblems.NoNewEmail,
                    _ => NotificationProblems.UnusableCode,
                })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("checkEmailCode")
            .WithTags("Notifications")
            .WithSummary("Confirms the new email address with the code that went there. From then on receipts go to it, and not to the one before.");
    }
}
