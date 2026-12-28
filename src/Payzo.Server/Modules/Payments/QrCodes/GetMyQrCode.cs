using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments.QrCodes;

/// <param name="Text">What the squares say. The app draws it, and never shows it as text.</param>
/// <param name="Name">The full name that people see who scan it.</param>
internal sealed record QrCodeResponse(string Text, string Name)
{
    /// <summary>Never the code or the name, so they can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

internal static class GetMyQrCode
{
    /// <summary>What the header with the rest of the limit calls it.</summary>
    private const string LimitName = "own-codes";

    /// <remarks>It is a <c>POST</c>, because it makes the code the first time, and a <c>GET</c> never changes anything.</remarks>
    public static void MapGetMyQrCode(this IEndpointRouteBuilder api) =>
        api.MapPost("/qr-code", async (
                HttpContext context, QrCodeStore codes, IPaymentAccounts accounts, CurrentCustomer customer, RateLimits limits, IOptions<PaymentsSettings> settings,
                CancellationToken cancellationToken) =>
            {
                var limit = await limits.TakeAsync($"{LimitName}:{customer.Id}", settings.Value.MostOwnCodesAnHour, TimeSpan.FromHours(1));
                limit.TellSignedInPerson(context, LimitName);
                if (!limit.IsAllowed)
                {
                    return PaymentProblems.TooManyQrCodes(context, limit.EndsIn);
                }

                // Nobody shows a code at which people can't pay.
                if (await accounts.FindReceivingAsync(customer.Id, cancellationToken) is not { } account)
                {
                    return await accounts.HasAnyAsync(cancellationToken) ? PaymentProblems.NoReceivingAccount : PaymentProblems.NoLinkedAccount;
                }

                return Results.Ok(new QrCodeResponse(QrCodeText.Of(await codes.GetMineAsync(cancellationToken)), account.Name));
            })
            .Produces<QrCodeResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("getMyQrCode")
            .WithTags("Payments")
            .WithSummary("The person's own QR code, with which others can pay them. It is made the first time, and stays the same.");
}
