using System.Security.Claims;
using System.Text.Json.Serialization;
using BankGateway.CoreSystem;
using BankGateway.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace BankGateway.Linking;

/// <summary>What a token stands for: a link at a bank. OpenIddict checks the token, and that it comes with its certificate.</summary>
internal sealed record LinkAtBank(BankSettings Bank, string Link)
{
    private const string LinkClaim = "link";

    public static ClaimsIdentity ToIdentity(BankSettings bank, string link, Person person) =>
        new ClaimsIdentity("bank-gateway", Claims.Name, Claims.Role)
            .SetClaim(Claims.Subject, SubjectOf(bank, person))
            .SetClaim(LinkRequests.BankParameter, bank.Id)
            .SetClaim(LinkClaim, link);

    public static LinkAtBank Of(ClaimsPrincipal token, GatewaySettings settings) =>
        new(settings.FindBank(token.GetClaim(LinkRequests.BankParameter)!)!, token.GetClaim(LinkClaim)!);

    /// <summary>Whether a token stands for a link at all.</summary>
    public static bool IsIn(ClaimsPrincipal token) => token.HasClaim(LinkClaim);

    /// <summary>Two banks can have the same reference for different people.</summary>
    public static string SubjectOf(BankSettings bank, Person person) => $"{bank.Id}:{person.Id}";

    public ICoreSystem CoreSystem(IServiceProvider services) => services.GetRequiredKeyedService<ICoreSystem>(Bank.Id);
}

/// <param name="Subject">The bank's lasting reference for this person.</param>
/// <param name="IsAdult">Whether the person is 18. Left out if the bank doesn't share it.</param>
internal sealed record UserInfo(
    [property: JsonPropertyName(Claims.Subject)] string Subject,
    [property: JsonPropertyName(Claims.Name)] string Name,
    [property: JsonPropertyName(LinkRequests.BankParameter)] string Bank,
    [property: JsonPropertyName("account_number")] string AccountNumber,
    [property: JsonPropertyName("age_over_18"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IsAdult);

/// <param name="PhoneNumber">In its international form, such as +963944123456.</param>
internal sealed record PhoneQuestion([property: JsonPropertyName(Claims.PhoneNumber)] string PhoneNumber);

/// <param name="Matches">Whether the bank knows this person by exactly this number.</param>
internal sealed record PhoneAnswer([property: JsonPropertyName("matches")] bool Matches);

internal static class LinkedPersonEndpoints
{
    private const int Adult = 18;

    public static void MapLinkedPerson(this IEndpointRouteBuilder app)
    {
        app.MapGet("/userinfo", async (HttpContext context, IOptions<GatewaySettings> settings, TimeProvider time, CancellationToken cancellationToken) =>
            {
                var at = LinkAtBank.Of(context.User, settings.Value);
                return await at.CoreSystem(context.RequestServices).FindPersonAsync(at.Link, cancellationToken) is { } person
                    ? Results.Ok(new UserInfo(LinkAtBank.SubjectOf(at.Bank, person), person.Name, at.Bank.Id, person.AccountNumber, IsAdult(person, time)))
                    : Results.Forbid(authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
            })
            .RequireAuthorization(Allows(LinkPermissions.Account, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme));

        // The bank never says which number it has. That would be more than anybody needs to know.
        app.MapPost("/phone-match", async (PhoneQuestion question, HttpContext context, IOptions<GatewaySettings> settings, CancellationToken cancellationToken) =>
            {
                var at = LinkAtBank.Of(context.User, settings.Value);
                return await at.CoreSystem(context.RequestServices).FindPersonAsync(at.Link, cancellationToken) is { } person
                    ? Results.Ok(new PhoneAnswer(person.PhoneNumber == question.PhoneNumber))
                    : Results.Forbid(authenticationSchemes: [OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme]);
            })
            .RequireAuthorization(Allows(LinkPermissions.Account, OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme));
    }

    /// <summary>For a partner whose token has this permission. OpenIddict has checked that it came with its certificate.</summary>
    internal static AuthorizationPolicy Allows(string permission, string scheme) =>
        new AuthorizationPolicyBuilder(scheme).RequireAuthenticatedUser().RequireAssertion(context => context.User.HasScope(permission)).Build();

    private static bool? IsAdult(Person person, TimeProvider time) =>
        person.BornOn is { } bornOn ? bornOn.AddYears(Adult) <= DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime) : null;
}
