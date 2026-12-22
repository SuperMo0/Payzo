using System.Security.Claims;
using BankGateway.Linking;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace TestBank.SignIn;

/// <summary>
/// The banks' own sign-in, without a password: whoever comes from a partner with a phone number that the partner has
/// checked, can use the test accounts of that number. That is fine for money that isn't real, and for nothing else.
/// </summary>
internal static class TestSignIn
{
    /// <summary>Somebody who chose an account. The gateway asks for this one.</summary>
    public const string Person = "test-person";

    /// <summary>Somebody whose phone number we know, and who hasn't chosen yet.</summary>
    public const string Visitor = "test-visitor";

    public const string BankClaim = "bank";
    public const string PhoneClaim = "phone_number";

    private static readonly TimeSpan Lasts = TimeSpan.FromMinutes(10);

    public static void AddTestSignIn(this IHostApplicationBuilder builder)
    {
        var isDevelopment = builder.Environment.IsDevelopment();
        builder.Services.AddAuthentication()
            .AddCookie(Visitor, options =>
            {
                options.Cookie = Cookie("visitor", isDevelopment);
                options.ExpireTimeSpan = Lasts;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized; // then comes the page for problems
                    return Task.CompletedTask;
                };
            })
            .AddCookie(Person, options =>
            {
                options.Cookie = Cookie("person", isDevelopment);
                options.ExpireTimeSpan = Lasts;
                options.SlidingExpiration = false;
                options.LoginPath = "/test-account";
                options.ReturnUrlParameter = "back";
                options.Events.OnRedirectToLogin = async context =>
                {
                    if (SignInRequest.From(context.Properties) is not { PhoneNumber: { } phone } request)
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }

                    // In an encrypted cookie, so the number is never in an address.
                    await context.HttpContext.SignInAsync(Visitor, As(Visitor, new(BankClaim, request.Bank), new(PhoneClaim, phone)));
                    context.Response.Redirect(context.RedirectUri);
                };
            });
    }

    public static ClaimsPrincipal As(string scheme, params Claim[] claims) => new(new ClaimsIdentity(claims, scheme));

    private static CookieBuilder Cookie(string name, bool isDevelopment) => new()
    {
        // The name makes a browser refuse one that another address tried to set. It needs HTTPS.
        Name = isDevelopment ? $"test-bank-{name}" : $"__Host-test-bank-{name}",
        SecurePolicy = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always,
        HttpOnly = true,
        SameSite = SameSiteMode.Lax, // people come from another site
        Path = "/",
        IsEssential = true,
    };
}
