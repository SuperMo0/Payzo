using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Payzo.Server.Tests.Accounts;
using TestBank.Controls;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The controls with which somebody tells the test bank to be difficult. Whoever reaches them can make a payment of somebody else fail. So
/// they are at an address of their own that only a setting opens, and each names exactly one account or one payment.
/// </summary>
public sealed class ControlTests(PayzoServer server) : PaymentsByHand(server)
{
    /// <summary>
    /// The bank as the public has it. Even somebody who writes into its database what the controls would write changes nothing, because
    /// nobody reads it.
    /// </summary>
    [Fact]
    public async Task Without_the_setting_there_are_no_controls()
    {
        using var client = Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        await Server.AskAsync(
            $"insert into core.behaviours values ('jasmine', '{payer.Account}', 0, 'NotEnoughMoney', null, null, true, false)", "test_bank_core");

        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, new Payment(payer.Account, await OpenAsync(), "100.00"))).Status);

        Assert.DoesNotContain(Bank.Services.GetServices<IHostedService>(), service => service is ControlsServer);
        await using var scope = Bank.Services.CreateAsyncScope();
        Assert.Null(scope.ServiceProvider.GetService<TestControls>());
        await AssertNothingHereAsync(client);
    }

    /// <summary>Real people with test money use a bank in production.</summary>
    [Fact]
    public void In_production_the_bank_refuses_to_start_with_controls()
    {
        Assert.Contains("TestBank:ControlsPort is for a developer's computer", Bank.RefusesToStartInProduction(("TestBank:ControlsPort", "8081")), StringComparison.Ordinal);
        Assert.DoesNotContain("ControlsPort", Bank.RefusesToStartInProduction(), StringComparison.Ordinal); // it has other reasons here
    }

    /// <summary>
    /// The bank's usual address leads to no control, whatever somebody writes into the request, and that of the controls to nothing else of
    /// the bank.
    /// </summary>
    [Fact]
    public async Task The_controls_are_at_an_address_of_their_own()
    {
        var port = TestBankServer.FreePort();
        await using var bank = Bank.Another(settings: [Bank.ItsName, ("TestBank:ControlsPort", $"{port}")]);
        using var controls = new HttpClient { BaseAddress = new($"http://localhost:{port}/") };
        using var usual = bank.NewClient(Ours);

        Assert.Equal(HttpStatusCode.OK, (await controls.GetAsync("accounts?phone=%2B963944000000", Cancelled)).StatusCode);
        foreach (var page in (string[])[".well-known/openid-configuration", ".well-known/jwks", "authorize", "health"])
        {
            Assert.Equal((page, HttpStatusCode.NotFound), (page, (await controls.GetAsync(page, Cancelled)).StatusCode));
        }

        await AssertNothingHereAsync(usual);
        usual.DefaultRequestHeaders.Host = $"localhost:{port}";
        await AssertNothingHereAsync(usual);
    }

    [Fact]
    public async Task A_control_names_one_account_and_nobody_else_notices()
    {
        var port = TestBankServer.FreePort();
        await using var bank = Bank.Another(settings: [Bank.ItsName, ("TestBank:ControlsPort", $"{port}")]);
        using var controls = new HttpClient { BaseAddress = new($"http://localhost:{port}/") };
        using var client = bank.NewClient(Ours);
        var (payer, other) = (await LinkAsync(client), await LinkAsync(client));
        var phone = await Server.AskAsync($"select phone_number from core.people join core.accounts on person_id = id where number = '{payer.Account}'", "test_bank_core");

        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(controls, $"accounts/jasmine/{payer.Account}", """{"refuses":"overLimit"}"""));

        Assert.Equal(("RJCT", "AM14"), Said(await OrderAsync(client, payer.Token, new Payment(payer.Account, other.Account, "100.00"))));
        Assert.Equal("ACCC", (await OrderAsync(client, other.Token, new Payment(other.Account, payer.Account, "100.00"))).Status);

        // Whoever knows somebody's phone number finds their accounts, and what was said about each.
        var found = Assert.Single((await controls.GetFromJsonAsync<JsonElement>($"accounts?phone={Uri.EscapeDataString(phone)}", Cancelled)).EnumerateArray());
        Assert.Equal(("jasmine", payer.Account, "overLimit"), (found.GetProperty("bank").GetString(), found.GetProperty("number").GetString(), found.GetProperty("told").GetProperty("refuses").GetString()));

        // Each control replaces the one before. An empty one takes it back.
        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(controls, $"accounts/jasmine/{payer.Account}", """{"saysArrived":false}"""));
        var payment = new Payment(payer.Account, other.Account, "100.00");
        Assert.Equal(("ACSC", null), Said(await OrderAsync(client, payer.Token, payment)));
        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(controls, $"accounts/jasmine/{payer.Account}", "{}"));
        Assert.Equal(("ACCC", null), Said(await AskAsync(client, payment)));

        // Money of one payment comes back, and never more than there is.
        Assert.Equal(HttpStatusCode.Conflict, await PostAsync(controls, $"payments/payzo/{payment.Reference}/returns", """{"amount":100.01}"""));
        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(controls, $"payments/payzo/{payment.Reference}/returns", """{"amount":60.00,"reason":"AC06"}"""));
        Assert.Equal(HttpStatusCode.Conflict, await PostAsync(controls, $"payments/payzo/{payment.Reference}/returns", """{"amount":40.01}"""));
        Assert.Contains("""<Amt Ccy="SYP">60.00</Amt><CdtDbtInd>CRDT</CdtDbtInd>""", (await AskAsync(client, payment)).Lines, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_control_that_makes_no_sense_changes_nothing()
    {
        var port = TestBankServer.FreePort();
        await using var bank = Bank.Another(settings: [Bank.ItsName, ("TestBank:ControlsPort", $"{port}")]);
        using var controls = new HttpClient { BaseAddress = new($"http://localhost:{port}/") };
        var account = await OpenAsync();

        foreach (var wrong in (string[])[
            """{"refuse":"overLimit"}""", """{"refuses":"booked"}""", """{"waitsSeconds":-1}""", """{"givesBack":{"afterSeconds":-1}}""", """{"givesBack":{"reason":"closed"}}""", "nonsense"])
        {
            Assert.Equal((wrong, HttpStatusCode.BadRequest), (wrong, await PostAsync(controls, $"accounts/jasmine/{account}", wrong)));
        }

        foreach (var nobodys in (string[])["accounts/jasmine/000", $"accounts/cloud/{account}", "accounts/jasmine/TEST-MONEY"])
        {
            Assert.Equal((nobodys, HttpStatusCode.NotFound), (nobodys, await PostAsync(controls, nobodys, "{}")));
        }

        Assert.Equal(HttpStatusCode.NotFound, await PostAsync(controls, $"payments/payzo/{Guid.NewGuid():N}/returns", """{"amount":1}"""));
        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(controls, $"payments/payzo/{Guid.NewGuid():N}/returns", """{"amount":0}"""));
        Assert.Equal("0", await Server.AskAsync($"select count(*) from core.behaviours where account_number = '{account}'", "test_bank_core"));
    }

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    private static async Task AssertNothingHereAsync(HttpClient client)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("accounts?phone=%2B963944000000", Cancelled)).StatusCode);
        // For an address that isn't there, the bank shows its page about problems, and that one can only be read. So whoever posts
        // something hears 405, as at any other address that isn't there.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await PostAsync(client, "nowhere", "{}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await PostAsync(client, "accounts/jasmine/000", "{}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await PostAsync(client, $"payments/payzo/{Guid.NewGuid():N}/returns", """{"amount":1}"""));
    }

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string address, string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        return (await client.PostAsync(address, content, Cancelled)).StatusCode;
    }
}
