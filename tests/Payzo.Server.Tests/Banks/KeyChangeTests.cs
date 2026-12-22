using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
