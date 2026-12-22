using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Operations;

namespace Payzo.Server.Security;

internal static class SecurityExtensions
{
    /// <summary>
    /// How long a key can be used. Don't shorten it: .NET refuses to work once the only key has expired, and then nobody can
    /// sign in and nothing that is encrypted can be read. See ADR 0002.
    /// </summary>
    private const int YearsOfAKey = 10;

    /// <summary>A release makes the next key when the newest one is this old.</summary>
    private static readonly TimeSpan NextKeyAfter = TimeSpan.FromDays(90);

    /// <summary>
    /// How long a new key waits. A copy of the server that is in use loads the keys again within a day, and a release
    /// restarts all of them.
    /// </summary>
    private static readonly TimeSpan NewKeyWaits = TimeSpan.FromDays(2);

    /// <summary>Everything that keeps secrets and personal data unreadable for others.</summary>
    public static void AddSecurity(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<Keys>().BindConfiguration(nameof(Keys)).ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<Keys>, Keys.Validator>();
        builder.Services.AddSingleton<KeyedHash>();
        builder.Services.AddSingleton<PersonalDataEncryption>();

        builder.AddDatabase<SecurityDbContext>(SecurityDbContext.Schema);
        // By itself, Data Protection also makes a key when it can open none of those that are there. What it encrypts with that
        // one is lost together with the wrong certificate. So only MakeKeyIfNeededAsync makes keys.
        var dataProtection = builder.Services.AddDataProtection()
            .SetApplicationName("payzo")
            .PersistKeysToDbContext<SecurityDbContext>()
            .DisableAutomaticKeyGeneration();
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
    /// Makes Data Protection's first key, or the next one if the newest is 90 days old. Only the <c>migrate</c> command
    /// does this, for all copies of the server.
    /// </summary>
    public static async Task MakeKeyIfNeededAsync(this IServiceProvider services)
    {
        _ = services.GetRequiredService<IOptions<Keys>>().Value; // stops here if the certificate isn't good

        // One at a time, or two releases at the same moment would each make a key. Reading and adding go on meanwhile.
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SecurityDbContext>().Database;
        await using var turn = await database.BeginTransactionAsync();
        await database.ExecuteSqlRawAsync("lock table security.data_protection_keys in share update exclusive mode");

        var manager = services.GetRequiredService<IKeyManager>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var usable = manager.GetAllKeys().Where(key => key.ExpirationDate > now).ToList();
        if (usable.Count == 0)
        {
            manager.CreateNewKey(now, now.AddYears(YearsOfAKey)); // nothing works without one, so it counts at once
        }
        else if (usable.Max(key => key.CreationDate) <= now - NextKeyAfter)
        {
            manager.CreateNewKey(now + NewKeyWaits, now.AddYears(YearsOfAKey));
        }

        await turn.CommitAsync();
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
