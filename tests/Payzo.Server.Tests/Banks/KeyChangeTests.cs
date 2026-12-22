using System.Net;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests.Banks;

/// <summary>A link lasts for a year, and no key has to. So each key can be changed, and what people agreed to goes on.</summary>
public sealed class KeyChangeTests(PayzoServer server)
{
    [Fact]
    public async Task A_link_goes_on_after_the_bank_has_changed_its_signing_key()
    {
        var (person, id) = await NewCustomerWithAccountAsync();
        var (before, next) = (KeyOfTheBank("Signing:0"), KeysTests.NewEllipticCertificate());

        // The next one signs now. A week later the old one is gone, as if somebody had stolen it.
        foreach (var keys in (string[][])[[next, before], [next]])
        {
            await using var bank = server.Bank.Another(settings: [server.Bank.ItsName, .. Listed("Gateway:Keys:Signing", keys)]);
            await using var payzo = server.Start(settings: ("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri));

            Assert.Equal((HttpStatusCode.OK, null), await BalanceAsync(person.Copy(payzo.Http), id));
        }
    }

    /// <summary>
    /// The certificate locks the keys that protect a partner's token. The old one stays behind the new one, and without it
    /// the gateway says so and stops, instead of ending every link.
    /// </summary>
    [Fact]
    public async Task A_link_goes_on_after_the_bank_has_changed_its_certificate_for_encryption()
    {
        const string name = "test_bank_gateway_changed";
        const string countKeys = "select count(*) from gateway.data_protection_keys";
        var database = await NewDatabaseAsync(name);
        var (before, next) = (KeyOfTheBank("Encryption:0"), KeysTests.NewCertificate());
        await using var first = server.Bank.Another(settings: database);
        await first.PrepareAsync();
        using var partner = first.NewClient(Partner.Ours);
        var (_, link) = await Partner.AskForTokenAsync(partner, await Partner.GetCodeAsync(first, partner));

        var said = Assert.ThrowsAny<Exception>(() => server.Bank.Another(settings: [database, .. Listed("Gateway:Keys:Encryption", [next])])).ToString();
        Assert.Contains("none belongs to a certificate in Gateway:Keys:Encryption", said, StringComparison.Ordinal);
        Assert.Equal("1", await server.AskAsync(countKeys, name));

        // The next release after 90 days brings a key that the new certificate locks. The older one is still needed.
        (string, string)[] changed = [first.ItsName, database, .. Listed("Gateway:Keys:Encryption", [next, before])];
        await using (var release = server.Bank.Another(new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(91)), settings: changed))
        {
            await release.PrepareAsync();
            await release.PrepareAsync(); // the one after that needs no other
        }

        Assert.Equal("2", await server.AskAsync(countKeys, name));
        await using var later = server.Bank.Another(settings: changed);
        using var again = later.NewClient(Partner.Ours);
        var (error, token) = await Partner.AskForTokenAsync(again, refreshToken: link.Refresh);
        Assert.Null(error);
        Assert.Equal(HttpStatusCode.OK, await Partner.StatusAsync(again, HttpMethod.Get, "userinfo", token.Access));
    }

    /// <summary>
    /// Somebody who can write to the gateway's database adds a key of their own, to make tokens with it. They can lock it
    /// as the gateway does, because the table shows the public half of its certificate. So this one isn't even locked.
    /// </summary>
    [Fact]
    public async Task A_key_that_somebody_else_put_into_the_database_is_not_used()
    {
        const string name = "test_bank_gateway_planted";
        var database = await NewDatabaseAsync(name);
        await using var bank = server.Bank.Another(settings: database);
        await bank.PrepareAsync();
        var folder = Directory.CreateTempSubdirectory();
        DataProtectionProvider.Create(folder, theirs => theirs.SetApplicationName("bank-gateway")).CreateProtector("any").Protect("text");
        var key = XElement.Load(folder.GetFiles().Single().FullName);
        folder.Delete(recursive: true);
        var planted = (Guid)key.Attribute("id")!;

        await server.AskAsync(
            $"insert into gateway.data_protection_keys (friendly_name, xml) values ('planted', $xml${key.ToString(SaveOptions.DisableFormatting)}$xml$)", name);
        Assert.NotEqual(planted, Assert.Single(KeysOf(bank)));

        // With the gateway's own signature, the very same key counts. So that is what keeps it out, and nothing else.
        bank.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository!.StoreElement(key, "signed");
        Assert.Contains(planted, KeysOf(bank));

        static IEnumerable<Guid> KeysOf(TestBankServer bank) => bank.Services.GetRequiredService<IKeyManager>().GetAllKeys().Select(one => one.KeyId);
    }

    /// <summary>The bank reads Payzo's keys only every few minutes. So the next one is there for a while before it signs.</summary>
    [Fact]
    public async Task Payzo_can_change_the_key_that_signs_its_messages()
    {
        var (person, id) = await NewCustomerWithAccountAsync();
        var (before, next) = (KeysTests.ForDevelopment["BankMessages:0"]!, KeysTests.NewEllipticCertificate());
        var port = TestBankServer.FreePort();
        await using var bank = server.Bank.Another(settings:
            [server.Bank.ItsName, ("Gateway:Partners:0:KeysAddress", $"http://localhost:{port}/api/v1/bank-keys")]);

        foreach (var keys in (string[][])[[before, next], [next, before], [next]])
        {
            await using var payzo = server.Start(
                port: port, settings: [("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri), .. Listed("Keys:BankMessages", keys)]);

            Assert.Equal((HttpStatusCode.OK, null), await BalanceAsync(person.Copy(payzo.Http), id));
        }
    }

    /// <summary>A database for one gateway alone, because its keys would confuse the others.</summary>
    private async Task<(string Name, string Value)> NewDatabaseAsync(string name)
    {
        await server.AskAsync($"create database {name} owner test_bank_gateway", "postgres");
        return ("Gateway:Database", server.BankDatabase("test_bank_gateway", name));
    }

    private static IEnumerable<(string, string)> Listed(string setting, string[] keys) => keys.Index().Select(key => ($"{setting}:{key.Index}", key.Item));

    private string KeyOfTheBank(string name) => server.Bank.Services.GetRequiredService<IConfiguration>()[$"Gateway:Keys:{name}"]!;

    private static async Task<(HttpStatusCode Status, string? Problem)> BalanceAsync(Browser browser, string id)
    {
        var answer = await browser.GetAsync($"/linked-accounts/{id}/balance");
        return (answer.Status, answer.Problem);
    }

    private async Task<(Browser Person, string Account)> NewCustomerWithAccountAsync()
    {
        var person = new Browser(server.Http);
        await person.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await person.LinkAsync(server.Bank)).Status);
        return (person, (await person.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetString()!);
    }
}
