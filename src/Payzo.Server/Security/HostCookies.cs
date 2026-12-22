namespace Payzo.Server.Security;

/// <summary>
/// Cookies for secrets. The browser sends them only over HTTPS (or to the computer itself), only from our own
/// pages, and never shows them to a script. <c>__Host-</c> makes it refuse one that a neighbouring address set.
/// </summary>
internal static class HostCookies
{
    public static void Set(HttpResponse response, string name, string value, TimeSpan lifetime)
    {
        var options = Options();
        options.MaxAge = lifetime;
        response.Cookies.Append(name, value, options);
    }

    public static void Delete(HttpResponse response, string name) => response.Cookies.Delete(name, Options());

    private static CookieOptions Options() =>
        new() { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" };
}
