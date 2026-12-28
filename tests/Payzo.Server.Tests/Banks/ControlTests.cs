using System.Net;
using System.Net.NetworkInformation;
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

    /// <summary>
    /// Real people with test money use a bank in production. Whoever writes that name in another way must not open the controls with it, so
    /// only the names count that are known not to be production.
    /// </summary>
    [Theory]
    [InlineData("Production")]
    [InlineData("Production ")]
    [InlineData("Prod")]
    [InlineData("Live")]
    public void Where_real_people_may_be_the_bank_refuses_to_start_with_controls(string environment)
    {
        Assert.Contains("TestBank:ControlsPort is for a developer's computer", Bank.RefusesToStartIn(environment, ("TestBank:ControlsPort", "8081")), StringComparison.Ordinal);
        Assert.DoesNotContain("ControlsPort", Bank.RefusesToStartIn(environment), StringComparison.Ordinal); // it has other reasons here
    }

    [Fact]
    public void On_staging_the_controls_are_no_reason_not_to_start() =>
        Assert.DoesNotContain("ControlsPort", Bank.RefusesToStartIn("Staging", ("TestBank:ControlsPort", "8081")), StringComparison.Ordinal); // the same other reasons

    /// <summary>
    /// By themselves they are only for the computer on which the bank runs, so that nobody else in the same Wi-Fi reaches them while a developer
    /// runs these tests. In a container, that would leave out everybody, so there a setting opens them.
    /// </summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData("true", false)]
    public async Task Only_a_setting_opens_the_controls_to_other_computers(string? setting, bool isOnlyHere)
    {
        var port = TestBankServer.FreePort();
        await using var bank = Bank.Another(settings:
            [Bank.ItsName, ("TestBank:ControlsPort", $"{port}"), .. setting is null ? Array.Empty<(string, string)>() : [("TestBank:ControlsForOtherComputers", setting)]]);

        var listening = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(one => one.Port == port).ToList();

        Assert.NotEmpty(listening);
        Assert.Equal(isOnlyHere, listening.All(one => IPAddress.IsLoopback(one.Address)));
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

        Assert.Equal(HttpStatusCode.OK, await PostAsync(controls, "accounts/search", """{"phone":"+963944000000"}"""));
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
        // The number is in the body, because an address stays in logs.
        using var question = new StringContent(JsonSerializer.Serialize(new { phone }), Encoding.UTF8, "application/json");
        using var answer = await controls.PostAsync("accounts/search", question, Cancelled);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var found = Assert.Single(JsonElement.Parse(await answer.Content.ReadAsStringAsync(Cancelled)).EnumerateArray());
        Assert.Equal(("jasmine", payer.Account, "overLimit"), (found.GetProperty("bank").GetString(), found.GetProperty("number").GetString(), found.GetProperty("told").GetProperty("refuses").GetString()));

        // What goes wrong with the bank's own messages is said in the same way.
        Assert.Equal(HttpStatusCode.NoContent, await PostAsync(controls, $"accounts/jasmine/{payer.Account}", """{"messages":"mixedUp"}"""));
        Assert.Equal("MixedUp", await Server.AskAsync($"select messages from core.behaviours where account_number = '{payer.Account}'", "test_bank_core"));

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

    /// <summary>
    /// The list of a day goes to whoever compares the books (#55). It has to say the same as the bank's answers, or the two would contradict
    /// each other for no reason. One account that says nothing holds up nobody else's lines.
    /// </summary>
    [Fact]
    public async Task What_somebody_told_an_account_holds_for_the_list_of_a_day_too()
    {
        await using var bank = Bank.Another(settings: [Bank.ItsName, ("TestBank:ControlsPort", $"{TestBankServer.FreePort()}")]);
        using var client = bank.NewClient(Ours);
        var (payer, usual, silent) = (await LinkAsync(client), await LinkAsync(client), await LinkAsync(client));
        await TellAsync(payer, new(SaysArrived: false));
        var (unsure, sure, unsaid) = (
            new Payment(payer.Account, usual.Account, "100.00"), new Payment(usual.Account, payer.Account, "7.00"), new Payment(silent.Account, usual.Account, "5.00"));
        Assert.Equal("ACSC", (await OrderAsync(client, payer.Token, unsure)).Status);
        await TellAsync(payer, new());
        Assert.Equal("ACCC", (await OrderAsync(client, usual.Token, sure)).Status);
        Assert.Equal("ACCC", (await OrderAsync(client, silent.Token, unsaid)).Status);
        await TellAsync(payer, new(SaysArrived: false));
        await TellAsync(silent, new(IsSilent: true));
        // Two of them, because midnight in Damascus can come right now.
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3)).DateTime);

        BankGateway.CoreSystem.Booking[] day =
        [
            .. await bank.AskCoreAsync(core => core.ListDayAsync(today, Cancelled)).WaitAsync(TimeSpan.FromSeconds(20), Cancelled),
            .. await bank.AskCoreAsync(core => core.ListDayAsync(today.AddDays(-1), Cancelled)).WaitAsync(TimeSpan.FromSeconds(20), Cancelled),
        ];

        // Both payments of the first account, whether money left it or came. It is the same in the answer to a question about one.
        foreach (var (payment, hasArrived) in ((Payment, bool)[])[(unsure, false), (sure, false), (unsaid, true)])
        {
            var line = Assert.Single(day, one => one.Reference == payment.Reference);
            Assert.Equal((payment.Amount, hasArrived, hasArrived), (payment.Amount, line.HasArrived, line.ArrivalReference is not null));
        }

        async Task TellAsync(LinkedPayer account, Wish wish)
        {
            await using var scope = bank.Services.CreateAsyncScope();
            Assert.True(await scope.ServiceProvider.GetRequiredService<TestControls>().TellAsync("jasmine", account.Account, wish, Cancelled));
        }
    }

    [Fact]
    public async Task A_control_that_makes_no_sense_changes_nothing()
    {
        var port = TestBankServer.FreePort();
        await using var bank = Bank.Another(settings: [Bank.ItsName, ("TestBank:ControlsPort", $"{port}")]);
        using var controls = new HttpClient { BaseAddress = new($"http://localhost:{port}/") };
        var account = await OpenAsync();

        foreach (var wrong in (string[])[
            """{"refuse":"overLimit"}""", """{"refuses":"booked"}""", """{"waitsSeconds":-1}""", """{"givesBack":{"afterSeconds":-1}}""", """{"givesBack":{"reason":"closed"}}""",
            """{"messages":"sometimes"}""", "nonsense"])
        {
            Assert.Equal((wrong, HttpStatusCode.BadRequest), (wrong, await PostAsync(controls, $"accounts/jasmine/{account}", wrong)));
        }

        foreach (var wrong in (string[])["{}", """{"phone":null}""", """{"number":"+963944000000"}""", $$"""{"phone":"{{new string('9', 51)}}"}"""])
        {
            Assert.Equal((wrong, HttpStatusCode.BadRequest), (wrong, await PostAsync(controls, "accounts/search", wrong)));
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
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("accounts/search", Cancelled)).StatusCode);
        // For an address that isn't there, the bank shows its page about problems, and that one can only be read. So whoever posts
        // something hears 405, as at any other address that isn't there.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await PostAsync(client, "nowhere", "{}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await PostAsync(client, "accounts/search", """{"phone":"+963944000000"}"""));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await PostAsync(client, "accounts/jasmine/000", "{}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, await PostAsync(client, $"payments/payzo/{Guid.NewGuid():N}/returns", """{"amount":1}"""));
    }

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string address, string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        return (await client.PostAsync(address, content, Cancelled)).StatusCode;
    }
}
