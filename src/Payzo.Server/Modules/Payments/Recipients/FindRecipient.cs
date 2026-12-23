using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Modules.Payments.Recipients;

/// <param name="Phone">As people type it. It comes in the body, because an address stays in logs.</param>
internal sealed record FindRecipientRequest([property: Required, MaxLength(50)] string Phone)
{
    /// <summary>Never the number, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <param name="Name">The full name, as the person's bank has it.</param>
internal sealed record RecipientResponse(string Name)
{
    /// <summary>Never the name, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

internal static class FindRecipient
{
    public static void MapFindRecipient(this IEndpointRouteBuilder api) =>
        api.MapPost("/recipients/search", async (FindRecipientRequest request, HttpContext context, RecipientSearch search, CancellationToken cancellationToken) =>
            {
                var result = await search.FindAsync(request.Phone, context, cancellationToken);
                return result.IsFound(out var recipient, out var refusal) ? Results.Ok(new RecipientResponse(recipient.Name)) : refusal;
            })
            .Produces<RecipientResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("findRecipient")
            .WithTags("Payments")
            .WithSummary("Says whose phone number this is, for somebody who wants to pay them. Each new number counts towards a daily limit.");
}
