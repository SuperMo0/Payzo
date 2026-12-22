namespace Payzo.Server.Security;

/// <summary>
/// Cookies for secrets. The browser sends them only over HTTPS (or to the computer itself), only from our own pages,
/// and never shows them to a script. The name makes it refuse one that a neighbouring address (<c>__Host-</c>) or a
/// script (<c>__Host-Http-</c>) tries to set. A browser that doesn't know the second name yet still keeps to the first.
/// </summary>
internal static class HostCookies
{
    public static CookieBuilder Named(string name) => new()
    {
        Name = $"__Host-Http-{name}",
        SecurePolicy = CookieSecurePolicy.Always,
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        IsEssential = true,
    };

    public static string? Read(this CookieBuilder cookie, HttpRequest request) =>
        request.Cookies[cookie.Name!] is { Length: > 0 } value ? value : null;

    public static void Set(this CookieBuilder cookie, HttpContext context, string value, TimeSpan lifetime)
    {
        var options = cookie.Build(context);
        options.MaxAge = lifetime;
        context.Response.Cookies.Append(cookie.Name!, value, options);
    }

    public static void Delete(this CookieBuilder cookie, HttpContext context) =>
        context.Response.Cookies.Delete(cookie.Name!, cookie.Build(context));
}
