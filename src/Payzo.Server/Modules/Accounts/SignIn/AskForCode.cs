using System.ComponentModel.DataAnnotations;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <param name="Phone">As the person typed it.</param>
/// <param name="BotCheck">
/// The solution of the sum from <c>GET /sign-in/bot-check</c>: base64 of the JSON that ALTCHA calls the payload.
/// </param>
/// <param name="ReceivedCode">
/// Only for somebody who heard <c>too-many-codes</c> or <c>too-many-wrong-codes</c>: a code that came to this number
/// before. It shows that they hold the phone, and then the number's limit doesn't stop them.
/// </param>
internal sealed record AskForCodeRequest(
    [property: Required(AllowEmptyStrings = true)] string Phone,
    [property: Required, StringLength(4096)] string BotCheck,
    [property: RegularExpression("^[0-9]{6}$")] string? ReceivedCode = null);

/// <param name="BotCheck">As in <see cref="AskForCodeRequest"/>.</param>
/// <param name="ReceivedCode">As in <see cref="AskForCodeRequest"/>.</param>
internal sealed record AskForNewCodeRequest(
    [property: Required, StringLength(4096)] string BotCheck,
    [property: RegularExpression("^[0-9]{6}$")] string? ReceivedCode = null);

internal static class AskForCode
{
    public static void MapAskForCode(this IEndpointRouteBuilder api)
    {
        api.MapPost("/sign-in/code", async (
                AskForCodeRequest request, HttpContext context, Phones phones, SignInAttempts attempts, BotCheck botCheck,
                SignInCodes codes, SignInState state, CodeLog log, CancellationToken cancellationToken) =>
            {
                if (!phones.TryRead(request.Phone, out var phone))
                {
                    return SignInProblems.InvalidPhone;
                }

                // Going back and typing the same number again needs no other code.
                var attempt = await attempts.FindAsync(context.Request);
                if (attempt?.Phone == phone && (attempt.IsProven || attempts.IsTooEarlyForAnotherCode(attempt)))
                {
                    return Results.Ok(await state.OfAsync(attempt, cancellationToken));
                }

                if (!await botCheck.PassesAsync(request.BotCheck))
                {
                    log.Refused(CodeRefusal.BotCheck);
                    return SignInProblems.Of(new(CodeRefusal.BotCheck), context);
                }

                // Sent before it is kept: if that fails, the person can ask again at once.
                var (sent, refused) = await codes.SendAsync(phone, context, request.ReceivedCode);
                if (sent is null)
                {
                    return SignInProblems.Of(refused!, context);
                }

                attempt = await attempts.StartAsync(context, phone, sent);
                return Results.Ok(await state.OfAsync(attempt, cancellationToken, codeWasSent: true));
            })
            .Produces<SignInResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithName("askForCode")
            .WithTags("Accounts")
            .WithSummary("Starts a sign-in or a sign-up: sends a code to a phone number.");

        api.MapPost("/sign-in/new-code", async (
                AskForNewCodeRequest request, HttpContext context, SignInAttempts attempts, BotCheck botCheck,
                SignInCodes codes, SignInState state, CodeLog log, CancellationToken cancellationToken) =>
            {
                if (await attempts.FindAsync(context.Request) is not { IsProven: false } attempt)
                {
                    return SignInProblems.WrongStep;
                }

                // Asked too early, or twice: the answer says how long to wait.
                if (!await attempts.TakeResendAsync(attempt))
                {
                    return Results.Ok(await state.OfAsync(attempt, cancellationToken));
                }

                SentCode? sent = null;
                NoCode? refused;
                try
                {
                    if (await botCheck.PassesAsync(request.BotCheck))
                    {
                        (sent, refused) = await codes.SendAsync(attempt.Phone, context, request.ReceivedCode);
                    }
                    else
                    {
                        refused = new(CodeRefusal.BotCheck);
                        log.Refused(CodeRefusal.BotCheck);
                    }
                }
                finally
                {
                    if (sent is null)
                    {
                        await attempts.GiveResendBackAsync(attempt);
                    }
                }

                if (sent is null)
                {
                    return SignInProblems.Of(refused!, context);
                }

                attempt = await attempts.ReplaceCodeAsync(attempt, sent);
                return Results.Ok(await state.OfAsync(attempt, cancellationToken, codeWasSent: true));
            })
            .Produces<SignInResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithName("askForNewCode")
            .WithTags("Accounts")
            .WithSummary("Sends another code, which replaces the last one.");
    }
}
