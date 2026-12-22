using System.Globalization;
using Microsoft.AspNetCore.Localization;
using Microsoft.Net.Http.Headers;

namespace Payzo.Server.Operations;

/// <summary>
/// Answers in the language the app asks for with <c>Accept-Language</c>, or else in Arabic. Endpoints that
/// send words to people read it from <see cref="Current"/>.
/// </summary>
internal static class RequestLanguage
{
    public const string Arabic = "ar";
    public const string English = "en";

    /// <summary>The language of the request being answered: <see cref="Arabic"/> or <see cref="English"/>.</summary>
    public static string Current => CultureInfo.CurrentUICulture.Name;

    public static void UseRequestLanguage(this IApplicationBuilder app)
    {
        app.UseRequestLocalization(new RequestLocalizationOptions
        {
            // Only words follow the language. Numbers and dates are written the same way for everyone.
            DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture, new CultureInfo(Arabic)),
            SupportedCultures = [CultureInfo.InvariantCulture],
            SupportedUICultures = [new CultureInfo(Arabic), new CultureInfo(English)],
            RequestCultureProviders = [new CustomRequestCultureProvider(FromAcceptLanguage)],
        });
        app.Use((context, next) =>
        {
            context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptLanguage);
            return next(context);
        });
    }

    // .NET's own provider reads only the first three languages, and takes "en;q=0" (anything but English) for English.
    private static Task<ProviderCultureResult?> FromAcceptLanguage(HttpContext context)
    {
        var wanted = context.Request.GetTypedHeaders().AcceptLanguage
            .Where(language => language.Quality != 0)
            .OrderByDescending(language => language.Quality ?? 1)
            .Select(language => language.Value)
            .ToList();
        return Task.FromResult(wanted is [] ? null : new ProviderCultureResult(wanted));
    }
}
