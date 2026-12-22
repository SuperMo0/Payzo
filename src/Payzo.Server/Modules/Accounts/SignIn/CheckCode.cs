using System.ComponentModel.DataAnnotations;
using Payzo.Server.Modules.Accounts.Codes;

namespace Payzo.Server.Modules.Accounts.SignIn;

internal sealed record CheckCodeRequest([property: Required, RegularExpression("^[0-9]{6}$")] string Code);

internal static class CheckCode
{
    public static void MapCheckCode(this IEndpointRouteBuilder api) =>
        api.MapPost("/sign-in/code/check", async (
                CheckCodeRequest request, HttpContext context, SignInAttempts attempts, Devices devices, SignInState state,
                CancellationToken cancellationToken) =>
            {
                if (await attempts.FindAsync(context.Request) is not { IsProven: false } attempt)
                {
                    return SignInProblems.WrongStep;
                }

                switch (await attempts.CheckCodeAsync(attempt, request.Code))
                {
                    case CodeCheck.Right:
                        devices.Remember(context, Devices.Of(context), attempt.Phone);
                        return Results.Ok(await state.OfAsync(attempt with { IsProven = true }, cancellationToken));
                    case CodeCheck.Wrong:
                        return SignInProblems.WrongCode;
                    default:
                        return SignInProblems.UnusableCode;
                }
            })
            .Produces<SignInResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("checkCode")
            .WithTags("Accounts")
            .WithSummary("Proves with the code that the phone number is the person's.");
}
