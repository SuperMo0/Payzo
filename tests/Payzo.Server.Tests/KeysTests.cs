using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Payzo.Server.Security;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests;

/// <summary>Outside a developer's own computer, the server doesn't start with missing or throwaway secrets.</summary>
public sealed class KeysTests(PayzoServer server)
{
    private const string Certificate = "Keys__DataProtection__0";
    private const string Hashing = "Keys__Hashing";
    private const string CountKeys = "select count(*) from security.data_protection_keys";

    [Fact]
    public async Task Without_secrets_it_does_not_start_and_says_which_are_missing()
    {
        var printed = await server.RefusesToStartInProductionAsync();

        Assert.Contains("Keys:DataProtection:0 is missing", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:Hashing is missing", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_public_ones_for_development_it_does_not_start()
    {
        var printed = await server.RefusesToStartInProductionAsync((Certificate, ForDevelopment["DataProtection:0"]!), (Hashing, ForDevelopment["Hashing"]!));

        Assert.Contains("Keys:DataProtection:0 is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:Hashing is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.DoesNotContain(ForDevelopment["Hashing"]!, printed, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // 32 zeros
    [InlineData("c2hvcnQ=")]
    [InlineData("nonsense")]
    public async Task With_a_key_for_hashing_that_is_none_it_does_not_start(string key)
    {
        var printed = await server.RefusesToStartInProductionAsync((Certificate, NewCertificate()), (Hashing, key));

        Assert.Matches("Keys:Hashing is (missing|nothing but zeros|not 32 bytes in base64)", printed);
        Assert.DoesNotContain("Keys:DataProtection", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_a_certificate_that_cannot_open_anything_it_does_not_start()
    {
        var good = NewCertificate();
        const string key = "-----BEGIN PRIVATE KEY-----";
        var withoutKey = good.Split(key)[0];
        var withAnothersKey = withoutKey + key + NewCertificate().Split(key)[1];

        var printed = await server.RefusesToStartInProductionAsync(
            (Certificate, good), ("Keys__DataProtection__1", withoutKey), ("Keys__DataProtection__2", withAnothersKey),
            ("Keys__DataProtection__3", "nonsense"), ("Keys__DataProtection__4", NewCertificate(bits: 1024)), (Hashing, NewHashingKey()));

        Assert.DoesNotContain("Keys:DataProtection:0", printed, StringComparison.Ordinal);
        foreach (var number in (int[])[1, 2, 3, 4])
        {
            Assert.Contains($"Keys:DataProtection:{number} is not a certificate in PEM with its private RSA key of 2048 bits or more", printed, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("BEGIN", printed, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "The CodeSender field is required")]
    [InlineData("7", "The field CodeSender is invalid")]
    [InlineData("DeveloperInbox", "SignIn:CodeSender can't be the developer inbox outside a developer's own computer")]
    public async Task With_good_secrets_it_still_needs_a_real_way_to_send_codes(string? sender, string reason)
    {
        var printed = await server.RefusesToStartInProductionAsync(
            (Certificate, NewCertificate()), (Hashing, NewHashingKey()), ("SignIn__CodeSender", sender ?? ""));

        Assert.Contains(reason, printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Keys:", printed, StringComparison.Ordinal);
    }

    /// <summary>All accounts would be unreadable, and new keys would only hide it.</summary>
    [Fact]
    public async Task With_secrets_that_do_not_fit_the_database_it_does_not_start_and_makes_no_new_keys()
    {
        var keys = await server.AskAsync(CountKeys);

        foreach (var wrong in ((string, string)[])[(Hashing, NewHashingKey()), (Certificate, NewCertificate())])
        {
            Assert.Contains("this server can use none of them", await server.RefusesToStartAsync(wrong), StringComparison.Ordinal);
        }

        Assert.Equal(keys, await server.AskAsync(CountKeys));
    }

    /// <summary>
    /// When it starts, a server can't look at the keys in a database that doesn't answer yet. With a key of its own it would
    /// then sign new people up, and their accounts would be lost with the wrong certificate.
    /// </summary>
    [Fact]
    public async Task With_the_wrong_certificate_it_makes_no_new_key_later_either()
    {
        const string name = "payzo_late";
        var database = await server.NewDatabaseAsync(name);
        await server.AskAsync($"alter database {name} with allow_connections false", "postgres");
        await using var wrong = server.Start(settings: [database, ("Keys:DataProtection:0", NewCertificate())]);
        Assert.Equal(HttpStatusCode.InternalServerError, (await new Browser(wrong.Http).GetAsync("/welcome")).Status);
        await server.AskAsync($"alter database {name} with allow_connections true", "postgres");
        Assert.Equal(HttpStatusCode.OK, (await new Browser(wrong.Http).GetAsync("/welcome")).Status);

        var refused = await new Browser(wrong.Http).AskForCodeAsync(Browser.NewNumber());

        Assert.Equal(HttpStatusCode.InternalServerError, refused.Status);
        Assert.Equal("1", await server.AskAsync(CountKeys, name));
        await using var right = server.Start(settings: database);
        await new Browser(right.Http).SignUpWithNewNumberAsync();
    }

    /// <summary>A new key comes with a release. If none came for 90 days, the server goes on with the last one.</summary>
    [Fact]
    public async Task A_key_that_has_expired_goes_on_until_a_release_brings_the_next()
    {
        const string name = "payzo_quiet";
        var database = await server.NewDatabaseAsync(name);
        await server.AskAsync("delete from security.data_protection_keys", name);
        await using var copy = server.Start(settings: database);
        var now = DateTimeOffset.UtcNow;
        copy.Services.GetRequiredService<IKeyManager>().CreateNewKey(now.AddDays(-100), now.AddDays(-10));

        var person = new Browser(copy.Http);
        await person.SignUpWithNewNumberAsync();
        Assert.Equal("1", await server.AskAsync(CountKeys, name));

        await server.MigrateAsync(name);
        Assert.Equal("2", await server.AskAsync(CountKeys, name));
        await server.MigrateAsync(name); // the next release needs no other
        Assert.Equal("2", await server.AskAsync(CountKeys, name));
        await using var later = server.Start(settings: database);
        Assert.Equal(HttpStatusCode.OK, (await person.Copy(later.Http).GetAsync("/me")).Status);
        await new Browser(later.Http).SignUpWithNewNumberAsync();
    }

    /// <summary>With another result, nobody would find their account any more. The expected one is from Python.</summary>
    [Fact]
    public void Each_purpose_has_hashes_of_its_own_and_they_never_change()
    {
        var hash = new KeyedHash(Options.Create(ForDevelopment.Get<Keys>()!));

        Assert.Equal("3D66616E7081B0956610D6F1F0187FBF292CB9689295E980925B0C364858A201", hash.Of("phone-lookup", "+963944123456"));
        Assert.NotEqual(hash.Of("phone-lookup", "+963944123456"), hash.Of("sign-in-code", "+963944123456"));
    }

    /// <summary>The secrets that everybody can read in the repository.</summary>
    public static IConfiguration ForDevelopment { get; } =
        new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json")).Build().GetSection("Keys");

    /// <summary>A certificate with its private key, as openssl makes it.</summary>
    public static string NewCertificate(int bits = 2048)
    {
        using var key = RSA.Create(bits);
        var request = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
        return $"{certificate.ExportCertificatePem()}\n{key.ExportPkcs8PrivateKeyPem()}\n";
    }

    private static string NewHashingKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
