using System.ComponentModel.DataAnnotations;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <param name="Phone">As the person typed it.</param>
internal sealed record AskForCodeRequest([property: Required(AllowEmptyStrings = true)] string Phone);

internal static class AskForCode
{
    public static void MapAskForCode(this IEndpointRouteBuilder api)
    {
        api.MapPost("/sign-in/code", async (
                AskForCodeRequest request, HttpContext context, Phones phones, SignInAttempts attempts, CodeLimits limits,
                ICodeSender sender, SignInState state, CancellationToken cancellationToken) =>
            {
                if (!phones.TryRead(request.Phone, out var phone))
                {
                    return SignInProblems.InvalidPhone;
                }

                // Going back and typing the same number again needs no other code.
                var attempt = await attempts.FindAsync(context.Request);
                if (attempt?.Phone != phone || !(attempt.IsProven || attempts.IsTooEarlyForAnotherCode(attempt)))
                {
                    if (await limits.TakeAsync(phones.Lookup(phone)) is { } wait)
                    {
                        return SignInProblems.TooManyCodes(context, wait);
                    }

                    // Sent before it is kept: if that fails, the person can ask again at once.
                    var code = SignInAttempts.NewCode();
                    await sender.SendAsync(phone, code, cancellationToken);
                    attempt = await attempts.StartAsync(context, phone, code);
                }

                return Results.Ok(await state.OfAsync(attempt, cancellationToken));
            })
            .Produces<SignInResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("askForCode")
            .WithTags("Accounts")
            .WithSummary("Starts a sign-in or a sign-up: sends a code to a phone number.");

        api.MapPost("/sign-in/new-code", async (
                HttpContext context, Phones phones, SignInAttempts attempts, CodeLimits limits,
                ICodeSender sender, SignInState state, CancellationToken cancellationToken) =>
            {
                if (await attempts.FindAsync(context.Request) is not { IsProven: false } attempt)
                {
                    return SignInProblems.WrongStep;
                }

                // Asked too early, or twice: the answer says how long to wait.
                if (await attempts.TakeResendAsync(attempt))
                {
                    if (await limits.TakeAsync(phones.Lookup(attempt.Phone)) is { } wait)
                    {
                        return SignInProblems.TooManyCodes(context, wait);
                    }

                    var code = SignInAttempts.NewCode();
                    await sender.SendAsync(attempt.Phone, code, cancellationToken);
                    attempt = await attempts.ReplaceCodeAsync(attempt, code);
                }

                return Results.Ok(await state.OfAsync(attempt, cancellationToken));
            })
            .Produces<SignInResponse>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("askForNewCode")
            .WithTags("Accounts")
            .WithSummary("Sends another code, which replaces the last one.");
    }
}
