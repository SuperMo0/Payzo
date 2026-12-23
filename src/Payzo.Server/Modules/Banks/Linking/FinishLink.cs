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
                FinishLinkRequest request, HttpContext context, BankConnections banks, LinkedAccounts accounts, UnusedPermissions permissions, ICustomerProfile profile,
                IOptions<BanksSettings> settings, ILogger<LinkedAccounts> logger, CancellationToken cancellationToken) =>
            {
                if (banks.FindConnection(request.Connection) is not { } connection)
                {
                    return LinkProblems.UnknownBank;
                }

                using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                patience.CancelAfter(settings.Value.Patience);
                UnusedPermission? unused = null;
                try
                {
                    var answer = new LinkReturn(request.Code, request.State, request.Iss, request.Error, settings.Value.ReturnAddressFor(context.Request, connection));
                    var linked = await connection.FinishLinkAsync(
                        answer, await profile.PhoneNumberAsync(cancellationToken), context,
                        async (bank, access) => unused = await permissions.KeepAsync(bank.Id, access), patience.Token);
                    if (linked is { IsAdult: false })
                    {
                        return LinkProblems.TooYoung;
                    }

                    if (!linked.PhoneMatches)
                    {
                        return LinkProblems.OtherPhone;
                    }

                    // From here on, nothing looks at the cancellation token: the bank has done its part, so Payzo does too.
                    var given = unused ?? throw new InvalidOperationException($"The connection {connection.Id} hasn't handed over what the bank gave.");
                    var result = await accounts.LinkAsync(linked, given, CancellationToken.None);
                    switch (result.Outcome)
                    {
                        case LinkOutcome.PersonHasAnotherAccount:
                            return LinkProblems.AlreadyOnPayzo;
                        case LinkOutcome.AccountHasAnotherPerson:
                            return LinkProblems.AnotherPerson;
                        case LinkOutcome.TooLate:
                            logger.LinkFailed(connection.Id, BankProblem.NotThisLink, "Payzo has begun to give its permission back. The link took more than a minute, or the clocks of two servers differ by as much.");
                            return LinkProblems.NotThisLink;
                    }

                    unused = result.Unused;
                    await profile.SetNameFromBankAsync(linked.Name, CancellationToken.None);
                    return Results.NoContent();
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
                finally
                {
                    // The new permission if the account wasn't linked, for whatever reason, and otherwise the one from before.
                    if (unused is not null)
                    {
                        await permissions.GiveBackAsync(unused);
                    }
                }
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
