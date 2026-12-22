using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Operations;

namespace Payzo.Server.Security;

internal static class SecurityExtensions
{
    /// <summary>Everything that keeps secrets and personal data unreadable for others.</summary>
    public static void AddSecurity(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<Keys>().BindConfiguration(nameof(Keys)).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<Keys>, Keys.Validator>();
        builder.Services.AddSingleton<KeyedHash>();
        builder.Services.AddSingleton<PersonalDataEncryption>();

        builder.AddDatabase<SecurityDbContext>(SecurityDbContext.Schema);
        var dataProtection = builder.Services.AddDataProtection()
            .SetApplicationName("payzo")
            .PersistKeysToDbContext<SecurityDbContext>();

        // Data Protection wants the certificates now, before the settings are checked. A bad one is left out here, and
        // Keys.Validator then stops the server.
        var certificates = (builder.Configuration.GetSection($"{nameof(Keys)}:{nameof(Keys.DataProtection)}").Get<string[]>() ?? [])
            .Select(Keys.ReadCertificate).OfType<X509Certificate2>().ToArray();
        if (certificates is [var first, ..])
        {
            dataProtection.ProtectKeysWithCertificate(first).UnprotectKeysWithAnyCertificate(certificates);
        }
    }

    /// <summary>
    /// Makes Data Protection's first key. The <c>migrate</c> command does it, so that two copies of the server that
    /// start at the same moment don't each make one.
    /// </summary>
    public static void MakeFirstKey(this IServiceProvider services)
    {
        _ = services.GetRequiredService<IOptions<Keys>>().Value; // stops here if the certificate isn't good
        services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Payzo.FirstKey").Protect("");
    }

    /// <summary>
    /// Refuses requests that a browser sends for another site, because it adds our cookies by itself. .NET decides,
    /// from the <c>Sec-Fetch-Site</c> and <c>Origin</c> headers that no page can change (RFC 10017, 6.1.3.3). By itself
    /// it only marks such requests, and only for forms. This holds for every endpoint, before anything reads the request.
    /// <c>GET</c> passes, so it must never change anything.
    /// </summary>
    public static void UseOwnPagesOnly(this WebApplication app)
    {
        var protection = app.Services.GetRequiredService<ICsrfProtection>();
        app.Use(async (context, next) =>
        {
            var verdict = await protection.ValidateAsync(context);
            await (verdict.IsAllowed ? next(context) : Problems.FromAnotherSite.ExecuteAsync(context));
        });
    }
}
