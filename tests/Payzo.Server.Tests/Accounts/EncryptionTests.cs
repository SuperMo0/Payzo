using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Security;

namespace Payzo.Server.Tests.Accounts;

/// <summary>What somebody learns, or can do, who gets hold of the database but not of the server's keys.</summary>
public sealed class EncryptionTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    [Fact]
    public async Task A_stolen_database_gives_away_neither_numbers_nor_PINs_nor_a_way_in()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var id = await server.IdOfAsync(number);

        // Everything that is kept about this person.
        var stolen = new List<byte[]>();
        foreach (var (table, column) in ((string, string)[])[("customers", "id"), ("sessions", "customer_id")])
        {
            using var row = JsonDocument.Parse(await server.AskAsync($"select to_jsonb(t) from accounts.{table} t where {column} = '{id}'"));
            stolen.AddRange(row.RootElement.EnumerateObject().SelectMany(value => ReadingsOf(value.Value.ToString())));
        }

        foreach (var form in (string[])[number, number[1..], number[4..], Browser.Pin, "$argon2id$", KeyIn(_browser.Cookies[Browser.SessionCookie])])
        {
            var bytes = Encoding.UTF8.GetBytes(form);
            Assert.DoesNotContain(stolen, kept => kept.AsSpan().IndexOf(bytes) >= 0);
            // A hash without a key is no protection for a number: there are only some million to try.
            if (form.Length < 20)
            {
                Assert.DoesNotContain(stolen, kept => kept.AsSpan().IndexOf(SHA256.HashData(bytes)) >= 0);
            }
        }

        // The keys that open all this are in the database too, but locked with a certificate that isn't.
        var keys = await server.AskAsync("select string_agg(xml, '') from security.data_protection_keys");
        Assert.Contains("<EncryptedData", keys, StringComparison.Ordinal);
        Assert.DoesNotContain("<masterKey", keys, StringComparison.Ordinal);

        // The text itself, and what it stands for if it is only written in another way.
        static IEnumerable<byte[]> ReadingsOf(string value)
        {
            yield return Encoding.UTF8.GetBytes(value);
            if (value.Length % 2 == 0 && value.All(char.IsAsciiHexDigit))
            {
                yield return Convert.FromHexString(value);
            }

            if (Base64Url.IsValid(value))
            {
                yield return Base64Url.DecodeFromChars(value);
            }
        }
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("pin_hash")]
    public async Task A_value_that_was_moved_to_another_row_is_noticed(string column)
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var attacker = new Browser(server.Http);
        var attackersNumber = Browser.NewNumber();
        await attacker.ProveAsync(attackersNumber);
        await attacker.SignUpAsync("730264");
        var otherPhone = new Browser(server.Http);
        await otherPhone.ProveAsync(number);

        // An attacker who can write to the database, but has no keys, gives somebody else their own value.
        await server.AskAsync(
            $"""
            update accounts.customers set {column} = (select {column} from accounts.customers where id = '{await server.IdOfAsync(attackersNumber)}')
            where id = '{await server.IdOfAsync(number)}' returning 1
            """);

        var answer = column == "phone" ? await _browser.GetAsync("/me") : await otherPhone.SignInAsync("730264");
        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        Assert.False(otherPhone.Cookies.ContainsKey(Browser.SessionCookie));
    }

    /// <summary>With the lookup of their own number, a code would let them in, and only the PIN would be left to guess.</summary>
    [Fact]
    public async Task A_lookup_that_was_moved_to_another_row_is_noticed()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var attackersNumber = Browser.NewNumber();
        var attacker = new Browser(server.Http);
        await attacker.ProveAsync(attackersNumber);
        var lookup = server.Services.GetRequiredService<Phones>().Lookup(new(attackersNumber));

        await server.AskAsync($"update accounts.customers set phone_lookup = '{lookup}' where id = '{await server.IdOfAsync(number)}'");

        Assert.Equal(HttpStatusCode.InternalServerError, (await attacker.SignInAsync()).Status); // even with the right PIN
        Assert.False(attacker.Cookies.ContainsKey(Browser.SessionCookie));
    }

    /// <summary>
    /// Somebody who can write to the database makes a key of their own, and with it a text that looks like one of ours.
    /// They can even lock the key as the server does, because the table shows the public half of its certificate.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_that_somebody_else_put_into_the_database_is_not_used(bool isLocked)
    {
        const string place = "accounts.customers.phone/1";
        var folder = Directory.CreateTempSubdirectory();
        var forged = new PersonalDataEncryption(DataProtectionProvider.Create(folder, theirs => theirs.SetApplicationName("payzo")))
            .Encrypt("forged", place);
        var key = XElement.Load(folder.GetFiles().Single().FullName);
        folder.Delete(recursive: true);
        if (isLocked)
        {
            var ours = XElement.Parse(await server.AskAsync("select xml from security.data_protection_keys order by id limit 1", PayzoServer.Second));
            using var certificate = X509CertificateLoader.LoadCertificate(
                Convert.FromBase64String(ours.Descendants().Single(element => element.Name.LocalName == "X509Certificate").Value));
            var secret = key.Descendants("masterKey").Single();
            var locked = new CertificateXmlEncryptor(certificate, NullLoggerFactory.Instance).Encrypt(secret);
            secret.ReplaceWith(new XElement(
                XName.Get("encryptedSecret", "http://schemas.asp.net/2015/03/dataProtection"),
                new XAttribute("decryptorType", locked.DecryptorType.AssemblyQualifiedName!),
                locked.EncryptedElement));
        }

        await server.AskAsync(
            $"insert into security.data_protection_keys (friendly_name, xml) values ('planted', $xml${key.ToString(SaveOptions.DisableFormatting)}$xml$)",
            PayzoServer.Second);

        await using var copy = server.Start(settings: server.SecondDatabase);
        Assert.Throws<CryptographicException>(() => Decrypt(copy));
        var printed = await server.PrintedWhenCallingAsync("/api/v1/session", ("ConnectionStrings__Payzo", server.SecondDatabase.Value));
        Assert.Contains($"Data Protection's key {(string?)key.Attribute("id")} has no seal of this server", printed, StringComparison.Ordinal);

        // Sealed by the server, the very same key works. So it is the seal that keeps it out, and nothing else.
        await using (var release = server.StartAsRelease(PayzoServer.Second))
        {
            release.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository!.StoreElement(key, "sealed");
        }

        await using var later = server.Start(settings: server.SecondDatabase);
        Assert.Equal("forged", Decrypt(later));

        string Decrypt(PayzoServer.RunningServer from) => from.Services.GetRequiredService<PersonalDataEncryption>().Decrypt(forged, place);
    }

    [Fact]
    public async Task The_certificate_can_be_changed_while_older_data_stays_readable()
    {
        await using var before = server.Start(settings: server.SecondDatabase);
        var person = new Browser(before.Http);
        var number = await person.SignUpWithNewNumberAsync();
        (string, string)[] certificates =
        [
            ("Keys:DataProtection:0", KeysTests.NewCertificate()),
            ("Keys:DataProtection:1", KeysTests.ForDevelopment["DataProtection:0"]!),
        ];
        await using var after = server.Start(settings: [server.SecondDatabase, .. certificates]);

        // A session and an account from before.
        Assert.Equal(HttpStatusCode.OK, (await person.Copy(after.Http).GetAsync("/me")).Status);
        var otherPhone = new Browser(after.Http);
        await otherPhone.ProveAsync(number);
        Assert.Equal(HttpStatusCode.NoContent, (await otherPhone.SignInAsync()).Status);

        // A release brings a new key. The new certificate locks it, so the old one can't open it.
        var now = DateTimeOffset.UtcNow;
        await using (var release = server.StartAsRelease(PayzoServer.Second, certificates))
        {
            release.Services.GetRequiredService<IKeyManager>().CreateNewKey(now, now.AddDays(90));
        }

        await using var released = server.Start(settings: [server.SecondDatabase, .. certificates]);
        var newPerson = new Browser(released.Http);
        await newPerson.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.OK, (await newPerson.GetAsync("/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await newPerson.Copy(before.Http).GetAsync("/me")).Status);
    }

    /// <summary>Names arrive with the banks. Their column is ready, and takes nothing but encrypted text.</summary>
    [Fact]
    public async Task A_name_is_encrypted_too()
    {
        await using var scope = server.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        var encryption = scope.ServiceProvider.GetRequiredService<PersonalDataEncryption>();
        var id = Guid.CreateVersion7();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(id);
        const string name = "ليلى حداد";

        await using (var transaction = await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            database.Add(new Customer
            {
                Id = id,
                Name = encryption.Encrypt(name, Customer.NamePlace(id)),
                Phone = encryption.Encrypt("+963944000000", Customer.PhonePlace(id)),
                UserName = $"{id}",
                PasswordHash = "",
                SecurityStamp = "",
                AdultConfirmedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await database.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        database.ChangeTracker.Clear();
        await using (await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            var customer = await database.Customers.SingleAsync(TestContext.Current.CancellationToken);
            Assert.Equal(name, encryption.Decrypt(customer.Name!.Value, Customer.NamePlace(id)));
            Assert.Throws<CryptographicException>(() => encryption.Decrypt(customer.Name!.Value, Customer.PhonePlace(id)));
        }

        var kept = Base64Url.DecodeFromChars(await server.AskAsync($"select name from accounts.customers where id = '{id}'"));
        Assert.Equal(-1, kept.AsSpan().IndexOf(Encoding.UTF8.GetBytes(name)));
    }

    /// <summary>The random key that finds the session, taken out of its cookie.</summary>
    private string KeyIn(string cookie)
    {
        var cookies = server.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var key = cookies.TicketDataFormat.Unprotect(cookie)!.Principal.Claims.Single().Value;
        Assert.Equal(43, key.Length); // 32 bytes in base64
        return key;
    }
}
