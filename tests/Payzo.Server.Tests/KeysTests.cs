using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;

namespace Payzo.Server.Tests;

/// <summary>Outside a developer's own computer, the server doesn't start with missing or throwaway secrets.</summary>
public sealed class KeysTests(PayzoServer server)
{
    private const string Certificate = "Keys__DataProtection__0";
    private const string PhoneLookup = "Keys__PhoneLookup";

    [Fact]
    public async Task Without_secrets_it_does_not_start_and_says_which_are_missing()
    {
        var printed = await server.RefusesToStartInProductionAsync();

        Assert.Contains("Keys:DataProtection:0 is missing", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:PhoneLookup is missing", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_public_ones_for_development_it_does_not_start()
    {
        var printed = await server.RefusesToStartInProductionAsync((Certificate, ForDevelopment["DataProtection:0"]!), (PhoneLookup, ForDevelopment["PhoneLookup"]!));

        Assert.Contains("Keys:DataProtection:0 is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:PhoneLookup is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.DoesNotContain(ForDevelopment["PhoneLookup"]!, printed, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")] // 32 zeros
    [InlineData("c2hvcnQ=")]
    [InlineData("nonsense")]
    public async Task With_a_lookup_key_that_is_none_it_does_not_start(string key)
    {
        var printed = await server.RefusesToStartInProductionAsync((Certificate, NewCertificate()), (PhoneLookup, key));

        Assert.Matches("Keys:PhoneLookup is (missing|nothing but zeros|not 32 bytes in base64)", printed);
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
            ("Keys__DataProtection__3", "nonsense"), (PhoneLookup, NewLookup()));

        Assert.DoesNotContain("Keys:DataProtection:0", printed, StringComparison.Ordinal);
        foreach (var number in (int[])[1, 2, 3])
        {
            Assert.Contains($"Keys:DataProtection:{number} is not a certificate with its private RSA key, in PEM", printed, StringComparison.Ordinal);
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
            (Certificate, NewCertificate()), (PhoneLookup, NewLookup()), ("SignIn__CodeSender", sender ?? ""));

        Assert.Contains(reason, printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Keys:", printed, StringComparison.Ordinal);
    }

    /// <summary>The secrets that everybody can read in the repository.</summary>
    public static IConfiguration ForDevelopment { get; } =
        new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json")).Build().GetSection("Keys");

    /// <summary>A certificate with its private key, as openssl makes it.</summary>
    public static string NewCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
        return $"{certificate.ExportCertificatePem()}\n{key.ExportPkcs8PrivateKeyPem()}\n";
    }

    private static string NewLookup() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
