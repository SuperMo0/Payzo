using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Banks.Linking;

/// <param name="BankId">One of the banks from <c>GET /banks</c>.</param>
internal sealed record StartLinkRequest([property: Required, MaxLength(50)] string BankId);

/// <param name="Address">The bank's own page. The app goes there in the same tab.</param>
internal sealed record StartLinkResponse(Uri Address);

internal static class StartLink
{
    public static void MapStartLink(this IEndpointRouteBuilder api) =>
        api.MapPost("/bank-links", async (
                StartLinkRequest request, [FromHeader(Name = IApprovalsInAdvance.Header)] string? approvalSecret, HttpContext context,
                CurrentCustomer customer, BankConnections banks, ICustomerProfile profile, IApprovalsInAdvance approvals, RateLimits limits, IOptions<BanksSettings> settings, ILogger<LinkedAccounts> logger, CancellationToken cancellationToken) =>
            {
                if (banks.Find(request.BankId) is not var (connection, bank))
                {
                    return LinkProblems.UnknownBank;
                }

                // Whoever finds an open phone can't link a bank account of their own to it.
                var check = await approvals.TakeAsync(approvalSecret, ApprovalSubject.LinkAccount);
                if (!check.IsApproved(out var approval, out var refusal))
                {
                    return refusal;
                }

                var limit = await limits.TakeAsync($"bank-links:{customer.Id}", settings.Value.MostLinksAnHour, TimeSpan.FromHours(1));
                limit.TellSignedInPerson(context, "bank-links");
                if (!limit.IsAllowed)
                {
                    return LinkProblems.TooManyLinks(context, limit.EndsIn);
                }

                using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                patience.CancelAfter(settings.Value.Patience);
                try
                {
                    var link = new LinkStart(
                        approval, customer.Id, bank, await profile.PhoneNumberAsync(cancellationToken), settings.Value.ReturnAddressFor(context.Request, connection));
                    return Results.Ok(new StartLinkResponse(await connection.StartLinkAsync(link, context, patience.Token)));
                }
                catch (BankConnectionException error)
                {
                    logger.LinkFailed(bank.Id, error.Problem, error.Message);
                    return LinkProblems.Of(error.Problem);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LinkFailed(bank.Id, BankProblem.NoAnswer, "It took too long.");
                    return LinkProblems.BankSilent;
                }
            })
            .Produces<StartLinkResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("startLink")
            .WithTags("Banks")
            .WithSummary("Asks a bank to link an account, and says where the person agrees to it. It needs an approval.");
}
