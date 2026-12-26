using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Payzo.Server.Security;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests;

/// <summary>Outside a developer's own computer, the server doesn't start with missing or throwaway secrets.</summary>
public sealed class KeysTests(PayzoServer server)
{
    private const string Certificate = "Keys__DataProtection__0";
    private const string Hashing = "Keys__Hashing";
    private const string BankConnection = "Keys__BankConnection";
    private const string BankMessages = "Keys__BankMessages__0";
    private const string BankArchive = "Keys__BankArchive";
    private const string Push = "Keys__Push__0";
    private const string CountKeys = "select count(*) from security.data_protection_keys";

    [Fact]
    public async Task Without_secrets_it_does_not_start_and_says_which_are_missing()
    {
        var printed = await server.RefusesToStartInProductionAsync();

        Assert.Contains("Keys:DataProtection:0 is missing", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:Hashing is missing", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:BankConnection is missing", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:BankMessages:0 is missing", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:BankArchive is missing", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:Push:0 is missing", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Email", printed, StringComparison.Ordinal); // only the worker sends any, so no server needs the password for that
    }

    [Fact]
    public async Task With_the_public_ones_for_development_it_does_not_start()
    {
        var printed = await server.RefusesToStartInProductionAsync(
            (Certificate, ForDevelopment["DataProtection:0"]!), (Hashing, ForDevelopment["Hashing"]!),
            (BankConnection, ForDevelopment["BankConnection"]!), (BankMessages, ForDevelopment["BankMessages:0"]!), (BankArchive, ForDevelopment["BankArchive"]!),
            (Push, ForDevelopment["Push:0"]!));

        Assert.Contains("Keys:DataProtection:0 is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:Hashing is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:BankConnection is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:BankMessages:0 is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:BankArchive is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:Push:0 is one of the public ones for a developer's own computer", printed, StringComparison.Ordinal);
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

    /// <summary>It never talks to banks and sends no codes, so whoever breaks into it finds nothing for that.</summary>
    [Fact]
    public async Task The_worker_needs_no_secret_that_only_the_servers_use()
    {
        var printed = await server.RefusesToStartInProductionAsync(("RunsAs", "Worker"));

        Assert.All(
            (string[])["Keys:DataProtection:0 is missing", "Keys:Hashing is missing", "Keys:Push:0 is missing", "SignIn:PublicAddress has to be", "Email:Server:Address", "Email:Server:Password is missing"],
            wrong => Assert.Contains(wrong, printed, StringComparison.Ordinal));
        Assert.All((string[])["Keys:Bank", "CodeSender", "Telegram", "Passkeys"], other => Assert.DoesNotContain(other, printed, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, "The CodeSender field is required")]
    [InlineData("7", "The field CodeSender is invalid")]
    [InlineData("DeveloperInbox", "SignIn:CodeSender can't be the developer inbox outside a developer's own computer")]
    [InlineData("Screen", "SignIn:CodeSender can't be the screen outside a demo")]
    [InlineData("Email", "CodeSender")] // an email never proves that a phone number is somebody's
    [InlineData("Telegram", "SignIn:PublicAddress has to be Payzo's own address, such as https://payzo.example")]
    public async Task With_good_secrets_it_still_needs_a_real_way_to_send_codes(string? sender, string reason)
    {
        var printed = await server.RefusesToStartInProductionAsync(
            (Certificate, NewCertificate()), (Hashing, NewHashingKey()), (BankConnection, NewCertificate()), (BankMessages, NewEllipticCertificate()), (BankArchive, NewArchive().Certificate),
            (Push, NewEllipticCertificate()), ("SignIn__CodeSender", sender ?? ""));

        Assert.Contains(reason, printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Keys:", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_two_kinds_of_keys_for_banks_mixed_up_it_does_not_start()
    {
        var printed = await server.RefusesToStartInProductionAsync((BankConnection, NewEllipticCertificate()), (BankMessages, NewCertificate()));

        Assert.Contains("Keys:BankConnection is not a certificate in PEM with its private RSA key", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:BankMessages:0 is not a certificate in PEM with its private elliptic key (P-256)", printed, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whoever has the private key of the archive can read everything that was ever kept. So it must never be on a server, and a
    /// server that gets it doesn't even start with it.
    /// </summary>
    [Fact]
    public async Task With_the_private_key_of_the_archive_it_does_not_start()
    {
        var (certificate, privateKey) = NewArchive();

        // In any order, and in any of the ways in which openssl writes one.
        foreach (var both in (string[])[certificate + privateKey, privateKey + certificate, certificate + privateKey.Replace("PRIVATE", "ENCRYPTED PRIVATE", StringComparison.Ordinal)])
        {
            var printed = await server.RefusesToStartAsync((BankArchive, both));

            Assert.Contains("Keys:BankArchive has its private key in it", printed, StringComparison.Ordinal);
            Assert.DoesNotContain("BEGIN", printed, StringComparison.Ordinal);
        }
    }

    /// <summary>The server has the private halves of its other keys. With one of them it could read what it keeps.</summary>
    [Fact]
    public async Task With_a_certificate_for_the_archive_that_the_server_could_open_or_that_is_too_weak_it_does_not_start()
    {
        var mine = NewCertificate(bits: 3072);

        Assert.Contains(
            "Keys:BankArchive has the same key as Keys:DataProtection:1",
            await server.RefusesToStartAsync(("Keys__DataProtection__1", mine), (BankArchive, mine.Split("-----BEGIN PRIVATE KEY-----")[0])), StringComparison.Ordinal);
        foreach (var wrong in (string[])["nonsense", NewArchive(bits: 2048).Certificate, NewEllipticCertificate().Split("-----BEGIN PRIVATE KEY-----")[0]])
        {
            Assert.Contains(
                "Keys:BankArchive is not a certificate in PEM with an RSA key of 3072 bits or more", await server.RefusesToStartAsync((BankArchive, wrong)), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("SignIn:Telegram:Token", "", "SignIn:Telegram:Token is missing")]
    [InlineData("SignIn:Telegram:Address", "http://telegram.example/", "SignIn:Telegram:Address has to start with https")]
    [InlineData("SignIn:PublicAddress", "http://payzo.example", "SignIn:PublicAddress has to be Payzo's own address")]
    [InlineData("SignIn:PublicAddress", "payzo.example", "SignIn:PublicAddress has to be Payzo's own address")]
    [InlineData("SignIn:DailyBudgetUsd", "0", "The field DailyBudgetUsd must be between")]
    public async Task Telegram_needs_an_account_an_address_and_a_budget(string setting, string value, string reason)
    {
        Assert.Contains(reason, await server.RefusesToStartAsync((setting, value)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Push:Contact", "", "The Contact field is required")]
    [InlineData("Push:Contact", "payzo@payzo.example", "Push:Contact has to start with mailto: or https:")]
    [InlineData("Push:Sender", "Inbox", "Push:Sender can't be the inbox outside a developer's own computer")]
    [InlineData("Push:Services:0", "com", "Push:Services has \"com\"")]
    [InlineData("Push:Services:0", "10.0.0.5", "Push:Services has \"10.0.0.5\"")]
    [InlineData("Push:Services:0", "https://push.example.com", "Push:Services has \"https://push.example.com\"")]
    public async Task Notifications_need_a_contact_and_go_only_to_real_names(string setting, string value, string reason)
    {
        Assert.Contains(reason, await server.RefusesToStartAsync((setting, value)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Email:Server:Address", "smtp.example.com", "Email:Server:Address has to be like smtps://smtp.example.com:465")]
    [InlineData("Email:Server:Address", "https://smtp.example.com", "Email:Server:Address has to be like smtps://smtp.example.com:465")]
    [InlineData("Email:Server:Address", "smtps://somebody:secret@smtp.example.com", "Email:Server:Address has to be like smtps://smtp.example.com:465")]
    [InlineData("Email:Server:User", "", "Email:Server:User is missing")]
    [InlineData("Email:Server:Password", "", "Email:Server:Password is missing")]
    [InlineData("Email:Server:From", "Payzo <receipts@payzo.example>", "Email:Server:From has to be an email address and nothing else")]
    [InlineData("Email:Server:IsDeveloperInbox", "true", "Email:Server:IsDeveloperInbox can't be true outside a developer's own computer")]
    [InlineData("Email:MostADay", "0", "The field MostADay must be between")]
    [InlineData("Email:KeptForCodes", "1000000", "Email:KeptForCodes has to be less than Email:MostADay")]
    public async Task The_worker_needs_an_encrypted_way_to_send_emails(string setting, string value, string reason)
    {
        var printed = await server.WorkerRefusesToStartAsync((setting, value));

        Assert.Contains(reason, printed, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", printed, StringComparison.Ordinal);
    }

    /// <summary>
    /// A passkey belongs to one domain. With the wrong one nobody could unlock with Face ID, and with somebody else's, a
    /// false page could.
    /// </summary>
    [Theory]
    [InlineData("", "Passkeys:Domain is missing")]
    [InlineData("localhost", "Passkeys:Domain can't be localhost outside a developer's own computer")]
    [InlineData("https://payzo.example", "Passkeys:Domain is not a domain, such as payzo.example")]
    [InlineData("payzo.example:443", "Passkeys:Domain is not a domain, such as payzo.example")]
    [InlineData("Payzo.example", "Passkeys:Domain is not a domain, such as payzo.example")]
    [InlineData("example", "Passkeys:Domain is not a domain, such as payzo.example")]
    [InlineData("10.0.0.1", "Passkeys:Domain is not a domain, such as payzo.example")]
    public async Task It_needs_to_know_its_own_domain_for_passkeys(string domain, string reason)
    {
        var printed = await server.RefusesToStartInProductionAsync(
            (Certificate, NewCertificate()), (Hashing, NewHashingKey()), ("Passkeys__Domain", domain));

        Assert.Contains(reason, printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_good_domain_is_nothing_to_complain_about()
    {
        var printed = await server.RefusesToStartInProductionAsync(
            (Certificate, NewCertificate()), (Hashing, NewHashingKey()), ("Passkeys__Domain", "app.payzo.example"));

        Assert.Contains("CodeSender", printed, StringComparison.Ordinal); // the only thing that is missing here
        Assert.DoesNotContain("Passkeys", printed, StringComparison.Ordinal);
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

    /// <summary>
    /// .NET refuses to work once its only key has expired. So ours live for years, and a release brings the next one when the
    /// newest is 90 days old.
    /// </summary>
    [Fact]
    public async Task A_key_goes_on_without_a_release_and_the_next_release_brings_another_that_counts_later()
    {
        const string name = "payzo_quiet";
        var database = await server.NewDatabaseAsync(name);
        var first = Assert.Single(await KeysOfAsync(database)).KeyId;
        await MakeOlderAsync(name, first, days: 100);
        await using var quiet = server.Start(settings: database);
        var person = new Browser(quiet.Http);
        await person.SignUpWithNewNumberAsync();
        Assert.Equal("1", await server.AskAsync(CountKeys, name));

        await server.MigrateAsync(name);
        await server.MigrateAsync(name); // the next release needs no other
        var second = Assert.Single(await KeysOfAsync(database), key => key.KeyId != first);
        Assert.Equal(2, (second.ActivationDate - second.CreationDate).TotalDays, tolerance: 0.01);
        await using var released = server.Start(settings: database);
        Assert.Equal(first, KeyInUse(released));

        await MakeOlderAsync(name, second.KeyId, days: 3);
        await using var later = server.Start(settings: database);
        Assert.Equal(second.KeyId, KeyInUse(later));
        Assert.Equal(HttpStatusCode.OK, (await person.Copy(later.Http).GetAsync("/me")).Status);
        var newPerson = new Browser(later.Http);
        await newPerson.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.OK, (await newPerson.GetAsync("/me")).Status);
    }

    [Theory]
    [InlineData("payzo_first_release", 0)]
    [InlineData("payzo_two_releases", 1)]
    public async Task Two_releases_at_the_same_moment_make_one_key(string name, int before)
    {
        var database = await server.NewDatabaseAsync(name);
        if (before == 0)
        {
            await server.AskAsync("delete from security.data_protection_keys", name);
        }
        else
        {
            await MakeOlderAsync(name, Assert.Single(await KeysOfAsync(database)).KeyId, days: 100);
        }

        // Nobody gets their turn before both have come for it.
        await using var connection = new NpgsqlConnection(server.ConnectionOfOwner(name));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var turn = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var take = new NpgsqlCommand("lock table security.data_protection_keys in share update exclusive mode", connection);
        await take.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        var releases = Task.WhenAll(server.MigrateAsync(name), server.MigrateAsync(name));
        const string waiting = """
            select count(*) from pg_locks
            where not granted and relation = 'security.data_protection_keys'::regclass
              and database = (select oid from pg_database where datname = current_database())
            """;
        while (await server.AskAsync(waiting, name) != "2")
        {
            Assert.False(releases.IsCompleted, "A release didn't wait for its turn.");
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        await turn.CommitAsync(TestContext.Current.CancellationToken);
        await releases;

        Assert.Equal($"{before + 1}", await server.AskAsync(CountKeys, name));
        await using var copy = server.Start(settings: database);
        await new Browser(copy.Http).SignUpWithNewNumberAsync();
    }

    /// <summary>One broken row would be enough to stop every server that starts, and <c>migrate</c> too.</summary>
    [Theory]
    [InlineData("insert into security.data_protection_keys (xml) values ('<junk')")]
    [InlineData("update security.data_protection_keys set xml = '<junk'")]
    [InlineData("delete from security.data_protection_keys")]
    public async Task The_server_can_only_read_the_keys(string change)
    {
        await using var connection = new NpgsqlConnection(server.AppDatabase);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var neverKept = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var read = new NpgsqlCommand(CountKeys, connection);
        Assert.Equal(1L, await read.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        await using var write = new NpgsqlCommand(change, connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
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
    public static string NewCertificate(int bits = 2048, string subject = "CN=test")
    {
        using var key = RSA.Create(bits);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], critical: false)); // a client's
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
        return $"{certificate.ExportCertificatePem()}\n{key.ExportPkcs8PrivateKeyPem()}\n";
    }

    /// <summary>What the owner of the archive makes: the certificate for the server, and the private key that stays with them.</summary>
    public static (string Certificate, string PrivateKey) NewArchive(int bits = 3072)
    {
        const string key = "-----BEGIN PRIVATE KEY-----";
        return NewCertificate(bits, "CN=payzo bank archive").Split(key) is [var certificate, var rest] ? (certificate, key + rest) : throw new InvalidOperationException();
    }

    /// <summary>The same with an elliptic key, which signs messages.</summary>
    public static string NewEllipticCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var certificate = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
        return $"{certificate.ExportCertificatePem()}\n{key.ExportPkcs8PrivateKeyPem()}\n";
    }

    private async Task<IReadOnlyCollection<IKey>> KeysOfAsync((string Name, string Value) database)
    {
        await using var copy = server.Start(settings: database);
        return copy.Services.GetRequiredService<IKeyManager>().GetAllKeys();
    }

    /// <summary>As if a key had been made so many days earlier. Its secret stays the same, and it gets a new seal.</summary>
    private async Task MakeOlderAsync(string name, Guid id, int days)
    {
        await using var release = server.StartAsRelease(name);
        var keys = release.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository!;
        var key = Assert.Single(keys.GetAllElements(), key => (Guid)key.Attribute("id")! == id);
        foreach (var date in (string[])["creationDate", "activationDate", "expirationDate"])
        {
            key.Element(date)!.SetValue((DateTimeOffset)key.Element(date)! - TimeSpan.FromDays(days));
        }

        await server.AskAsync($"delete from security.data_protection_keys where xml like '%{id}%'", name);
        keys.StoreElement(key, $"key-{id}");
    }

    /// <summary>What Data Protection encrypts starts with four bytes that never change and the id of its key.</summary>
    private static Guid KeyInUse(PayzoServer.RunningServer copy) =>
        new(copy.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect([1]).AsSpan(4, 16));

    public static string NewHashingKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
