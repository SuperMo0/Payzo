using System.Security.Cryptography.X509Certificates;
using BankGateway.Database;
using BankGateway.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BankGateway.Protection;

/// <summary>
/// The keys of ASP.NET Core Data Protection. They protect everything that only the gateway itself reads again: its tokens,
/// the answers it gave, and its cookies. Partners keep a token for as long as a link lasts, so without these keys every
/// link would end.
/// </summary>
internal static class ProtectionKeys
{
    /// <summary>
    /// How long a key can be used. Don't shorten it: .NET refuses to work once the only key has expired. Microsoft's page
    /// says otherwise, but .NET 11.0.1 does it.
    /// </summary>
    private const int YearsOfAKey = 10;

    /// <summary><see cref="GatewayExtensions.MigrateBankGatewayAsync"/> makes the next key when the newest one is this old.</summary>
    private static readonly TimeSpan NextKeyAfter = TimeSpan.FromDays(90);

    /// <summary>How long a new key waits. A copy of the gateway that is in use loads the keys again within a day.</summary>
    private static readonly TimeSpan NewKeyWaits = TimeSpan.FromDays(2);

    public static void AddProtectionKeys(this IHostApplicationBuilder builder)
    {
        // By itself, Data Protection also makes a key when it can use none of those that are there. A wrong certificate
        // would then end every link, and nobody would hear of it. So only MakeKeyIfNeededAsync makes keys.
        var protection = builder.Services.AddDataProtection()
            .SetApplicationName("bank-gateway")
            .PersistKeysToDbContext<GatewayDbContext>()
            .DisableAutomaticKeyGeneration();
        builder.Services.AddOptions<KeyManagementOptions>().PostConfigure<GatewayKeys, ILogger<SealedKeys>>(
            (options, keys, logger) => options.XmlRepository = new SealedKeys(options.XmlRepository!, keys.Encryption, logger));

        // Data Protection wants the certificates now, before the settings are checked. A bad one is left out here, and the
        // check then stops the program.
        var certificates = (builder.Configuration.GetSection($"{GatewaySettings.Section}:{nameof(GatewaySettings.Keys)}:{nameof(KeySettings.Encryption)}").Get<string[]>() ?? [])
            .Select(KeySettings.Read).OfType<X509Certificate2>().ToArray();
        if (certificates is [var first, ..])
        {
            protection.ProtectKeysWithCertificate(first).UnprotectKeysWithAnyCertificate(certificates);
        }
    }

    /// <summary>Makes the first key, or the next one if the newest is 90 days old.</summary>
    public static async Task MakeKeyIfNeededAsync(IServiceProvider services)
    {
        // One at a time, or two that run at the same moment would each make a key. Reading and adding go on meanwhile.
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<GatewayDbContext>().Database;
        await using var turn = await database.BeginTransactionAsync();
        await database.ExecuteSqlRawAsync("lock table gateway.data_protection_keys in share update exclusive mode");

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
    /// Stops a program that can use none of the keys, because a certificate is missing in the settings. Otherwise every
    /// request would fail. A database that doesn't answer yet is no reason to stop.
    /// </summary>
    public static void Check(IServiceProvider services)
    {
        try
        {
            _ = services.GetRequiredService<IKeyManager>().GetAllKeys();
        }
        catch (Exception error) when (error is not NoUsableKeyException)
        {
        }
    }
}
