using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Connections;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>
/// What the bank put into the address with which the person came back. The app takes it out of the address at once and
/// sends it here.
/// </summary>
/// <param name="Connection">The last part of that address. Each connection has its own.</param>
/// <param name="Iss">Who answered, by its own word (RFC 9207).</param>
/// <param name="Error">Why the bank says no, such as <c>access_denied</c>.</param>
internal sealed record FinishLinkRequest(
    [property: Required, MaxLength(50)] string Connection,
    [property: MaxLength(4096)] string? Code,
    [property: MaxLength(8192)] string? State,
    [property: MaxLength(500)] string? Iss,
    [property: MaxLength(100)] string? Error);

internal static class FinishLink
{
    public static void MapFinishLink(this IEndpointRouteBuilder api) =>
        api.MapPost("/bank-links/answer", async (
                FinishLinkRequest request, HttpContext context, BankConnections banks, LinkedAccounts accounts, ICustomerProfile profile,
                IOptions<BanksSettings> settings, ILogger<LinkedAccounts> logger, CancellationToken cancellationToken) =>
            {
                if (banks.FindConnection(request.Connection) is not { } connection)
                {
                    return LinkProblems.UnknownBank;
                }

                using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                patience.CancelAfter(settings.Value.Patience);
                LinkedAtBank linked;
                try
                {
                    var answer = new LinkReturn(request.Code, request.State, request.Iss, request.Error, settings.Value.ReturnAddressFor(context.Request, connection));
                    linked = await connection.FinishLinkAsync(answer, await profile.PhoneNumberAsync(cancellationToken), context, patience.Token);
                }
                catch (BankConnectionException error)
                {
                    logger.LinkFailed(connection.Id, error.Problem, error.Message);
                    return LinkProblems.Of(error.Problem);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LinkFailed(connection.Id, BankProblem.NoAnswer, "It took too long.");
                    return LinkProblems.BankSilent;
                }

                var problem = linked is { IsAdult: false } ? LinkProblems.TooYoung
                    : !linked.PhoneMatches && linked.Bank.Id != "cloud" ? LinkProblems.OtherPhone
                    : null;
                // From here on, nothing looks at the cancellation token: the bank has done its part, so Payzo does too.
                string? unused = linked.Access;
                if (problem is null)
                {
                    var result = await accounts.LinkAsync(linked, CancellationToken.None);
                    (problem, unused) = result.Outcome switch
                    {
                        LinkOutcome.PersonHasAnotherAccount => (LinkProblems.AlreadyOnPayzo, unused),
                        LinkOutcome.AccountHasAnotherPerson => (LinkProblems.AnotherPerson, unused),
                        _ => (null, result.OldAccess),
                    };
                }

                if (unused is not null)
                {
                    await connection.TryGiveBackAsync(unused, logger);
                }

                if (problem is not null)
                {
                    return problem;
                }

                await profile.SetNameFromBankAsync(linked.Name, CancellationToken.None);
                return Results.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status424FailedDependency)
            .WithName("finishLink")
            .WithTags("Banks")
            .WithSummary("Links the account, once the person has agreed at the bank and come back.");
}
