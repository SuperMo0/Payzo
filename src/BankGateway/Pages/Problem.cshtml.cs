using BankGateway.Settings;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace BankGateway.Pages;

/// <summary>
/// For a person whose link can't go on here, for example because its five minutes are over. The gateway doesn't know any
/// more where they came from, so it offers the way back to the app that the address names.
/// </summary>
[IgnoreAntiforgeryToken]
[ResponseCache(NoStore = true)]
internal sealed class ProblemModel(IOptions<GatewaySettings> settings) : PageModel
{
    public PartnerSettings? Partner { get; private set; }

    public void OnGet() => Find();

    /// <summary>The page also takes the place of the answer to a form.</summary>
    public void OnPost() => Find();

    private void Find()
    {
        var original = QueryHelpers.ParseQuery(HttpContext.Features.Get<IStatusCodeReExecuteFeature>()?.OriginalQueryString);
        var id = Request.HasFormContentType ? Request.Form[Parameters.ClientId] : original.GetValueOrDefault(Parameters.ClientId);
        var partners = settings.Value.Partners;
        // After the browser's own way back, the address names nobody. With one partner, there is no question who it was.
        Partner = partners.SingleOrDefault(partner => partner.Id == id) ?? (partners is [var only] ? only : null);
        if (Response.StatusCode == StatusCodes.Status200OK)
        {
            Response.StatusCode = StatusCodes.Status404NotFound; // somebody opened this address itself
        }
    }
}
