using BankGateway.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BankGateway.Linking;

/// <summary>
/// What a browser may do with the bank's pages: show them and send their forms, and nothing else. No script runs but the
/// gateway's own file, no other site can put the pages into a frame to make somebody tap "Agree" unseen, and the next
/// site doesn't learn their address.
/// </summary>
internal static class PageRules
{
    public static Task ApplyAsync(HttpContext context, RequestDelegate next)
    {
        // After "Agree", the browser goes on to the partner, and it counts that as part of sending the form.
        var partners = context.RequestServices.GetRequiredService<IOptions<GatewaySettings>>().Value.Partners
            .SelectMany(partner => partner.ReturnAddresses)
            .Select(address => address.GetLeftPart(UriPartial.Authority))
            .Distinct();
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy =
            $"default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; base-uri 'none'; frame-ancestors 'none'; form-action 'self' {string.Join(' ', partners)}";
        headers["Referrer-Policy"] = "no-referrer";
        headers.XContentTypeOptions = "nosniff";
        headers["Permissions-Policy"] = "camera=(), geolocation=(), microphone=(), payment=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        return next(context);
    }
}
