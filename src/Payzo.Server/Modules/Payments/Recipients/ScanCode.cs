using System.ComponentModel.DataAnnotations;
using Payzo.Server.Modules.Payments.QrCodes;

namespace Payzo.Server.Modules.Payments.Recipients;

/// <param name="Code">The whole text of the code, as the camera has read it. It comes in the body, because an address stays in logs.</param>
internal sealed record ScanCodeRequest([property: Required, MaxLength(EmvQrCode.Longest)] string Code)
{
    /// <summary>Never the code, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

internal static class ScanCode
{
    public static void MapScanCode(this IEndpointRouteBuilder api) =>
        api.MapPost("/recipients/scan", async (ScanCodeRequest request, HttpContext context, RecipientSearch search, CancellationToken cancellationToken) =>
            {
                var result = await search.FindByCodeAsync(request.Code, context, cancellationToken);
                return result.IsFound(out var recipient, out var refusal) ? Results.Ok(new RecipientResponse(recipient.Name)) : refusal;
            })
            .Produces<RecipientResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("scanCode")
            .WithTags("Payments")
            .WithSummary("Says whose QR code this is, for somebody who wants to pay them.");
}
