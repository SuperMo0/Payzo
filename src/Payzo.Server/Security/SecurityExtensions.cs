using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Operations;

namespace Payzo.Server.Security;

internal static class SecurityExtensions
{
    /// <summary>Everything that keeps secrets and personal data unreadable for others.</summary>
    /// <param name="builder">The server.</param>
    /// <param name="makesKeys">
    /// Whether Data Protection makes a new key when it needs one, as <c>migrate</c> does. By itself it also does that when
    /// it can open none of those that are there. What is encrypted with such a key is lost with the wrong certificate.
    /// </param>
    public static void AddSecurity(this IHostApplicationBuilder builder, bool makesKeys)
    {
        builder.Services.AddOptions<Keys>().BindConfiguration(nameof(Keys)).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<Keys>, Keys.Validator>();
        builder.Services.AddSingleton<KeyedHash>();
        builder.Services.AddSingleton<PersonalDataEncryption>();

        builder.AddDatabase<SecurityDbContext>(SecurityDbContext.Schema);
        var dataProtection = builder.Services.AddDataProtection()
            .SetApplicationName("payzo")
            .PersistKeysToDbContext<SecurityDbContext>();
        if (!makesKeys)
        {
            dataProtection.DisableAutomaticKeyGeneration();
        }

        builder.Services.AddOptions<KeyManagementOptions>().PostConfigure<KeyedHash, ILogger<SealedKeys>>(
            (options, hash, logger) => options.XmlRepository = new SealedKeys(options.XmlRepository!, hash, logger));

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
    /// Makes Data Protection's first key, or the next one if the last has expired or will within two days. Only the
    /// <c>migrate</c> command does this, once for all copies of the server.
    /// </summary>
    public static void MakeKeyIfNeeded(this IServiceProvider services)
    {
        _ = services.GetRequiredService<IOptions<Keys>>().Value; // stops here if the certificate isn't good
        services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Payzo.NewKey").Protect("");
    }

    /// <summary>
    /// Stops a server that can use none of the keys in the database, because a setting is wrong. Data Protection would only
    /// log that, and fail at each request. A database that doesn't answer yet is no reason to stop.
    /// </summary>
    public static void CheckKeys(this IServiceProvider services)
    {
        IReadOnlyCollection<IKey> keys;
        try
        {
            keys = services.GetRequiredService<IKeyManager>().GetAllKeys();
        }
        catch (Exception error) when (error is not NoUsableKeyException)
        {
            return;
        }

        if (keys.Count > 0 && !keys.Any(CanBeOpened))
        {
            throw new NoUsableKeyException();
        }

        static bool CanBeOpened(IKey key)
        {
            try
            {
                return key.CreateEncryptor() is not null;
            }
            catch (CryptographicException)
            {
                return false;
            }
        }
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
