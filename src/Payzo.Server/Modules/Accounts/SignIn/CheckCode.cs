using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Modules.Accounts.SignIn;

internal sealed record CheckCodeRequest([property: Required, RegularExpression("^[0-9]{6}$")] string Code);

internal static class CheckCode
{
    public static void MapCheckCode(this IEndpointRouteBuilder api) =>
        api.MapPost("/sign-in/code/check", async (
                CheckCodeRequest request, HttpContext context, SignInAttempts attempts, SignInState state,
                CancellationToken cancellationToken) =>
                await attempts.FindAsync(context.Request) is not { IsProven: false } attempt
                    ? SignInProblems.WrongStep
                    : await attempts.CheckCodeAsync(attempt, request.Code) switch
                    {
                        CodeCheck.Right => Results.Ok(await state.OfAsync(attempt with { IsProven = true }, cancellationToken)),
                        CodeCheck.Wrong => SignInProblems.WrongCode,
                        _ => SignInProblems.UnusableCode,
                    })
            .Produces<SignInResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("checkCode")
            .WithTags("Accounts")
            .WithSummary("Proves with the code that the phone number is the person's.");
}
