using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests.Banks;

/// <summary>Linking an account at the test bank, as a person does it: through the app's API and the bank's own pages.</summary>
public sealed class LinkTests(PayzoServer server)
{
    private const string CoreBooks = "test_bank_core";

    private readonly Browser _browser = new(server.Http);

    private TestBankServer Bank => server.Bank;

    [Fact]
    public async Task A_person_opens_a_test_account_and_comes_back_with_their_name_from_the_bank()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        Assert.Equal("null", (await _browser.GetAsync("/me")).Body.GetProperty("name").GetRawText());
        Assert.Empty(await _browser.AccountsAsync());

        var page = await _browser.GoToBankAsync(Bank);
        Assert.Contains("بنك الياسمين التجريبي", page.Text, StringComparison.Ordinal);
        Assert.Contains("المال فيه ليس حقيقياً", page.Text, StringComparison.Ordinal);
        page = await page.TapAsync(Linking.OpenAccount);
        Assert.Contains("بايزو", page.Text, StringComparison.Ordinal);
        Assert.Contains("رصيده", page.Text, StringComparison.Ordinal);
        Assert.Contains("إرسال الدفعات", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("أجور الخدمة", page.Text, StringComparison.Ordinal); // only shops are asked for this one
        page = await page.TapAsync(Linking.Agree);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ComeBackAsync(page.Address)).Status);

        var (name, account) = await AtTheBankAsync(number);
        Assert.Equal(name, (await _browser.GetAsync("/me")).Body.GetProperty("name").GetString());
        Assert.Equal([$"بنك الياسمين التجريبي {account[^4..]}"], await _browser.AccountsAsync());
        Assert.DoesNotContain(account, (await _browser.GetAsync("/linked-accounts")).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_connection_reaches_two_banks_that_can_do_different_things()
    {
        await _browser.SignUpWithNewNumberAsync();
        _browser.Headers["Accept-Language"] = "en";

        var banks = (await _browser.GetAsync("/banks")).Body;
        Assert.Equal(
            """[{"id":"jasmine","name":"Jasmine Test Bank","abilities":["liveBalance","findName","instantAnswer"]},{"id":"cloud","name":"Cloud Test Bank","abilities":["findName","instantAnswer"]}]""",
            banks.GetRawText());

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank, "jasmine", "Open a test account", "I agree")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank, "cloud", "Open a test account", "I agree")).Status);
        Assert.Equal(["Jasmine Test Bank", "Cloud Test Bank"], (await _browser.AccountsAsync()).Select(account => account[..^5]));
    }

    [Fact]
    public async Task Another_bank_with_a_connection_of_its_own_works_beside_them()
    {
        await using var palm = Bank.Another(settings: [("Gateway:Banks:2:Id", "palm"), ("Gateway:Banks:2:Name:Ar", "بنك النخلة التجريبي"), ("Gateway:Partners:0:ReturnAddresses:1", $"{TestBankServer.ReturnTo}/palm")]);
        await palm.PrepareAsync();
        await using var copy = server.Start(settings:
        [
            ("Banks:Gateways:1:Id", "palm"), ("Banks:Gateways:1:IsTest", "true"),
            ("Banks:Gateways:1:Issuer", palm.Address.AbsoluteUri), ("Banks:Gateways:1:ServerAddress", palm.Address.AbsoluteUri),
            ("Banks:Gateways:1:Certificate", await File.ReadAllTextAsync(TestBankServer.FileOf("tls.crt"), TestContext.Current.CancellationToken)),
            ("Banks:Gateways:1:Banks:0:Id", "palm"), ("Banks:Gateways:1:Banks:0:ArabicName", "بنك النخلة التجريبي"),
        ]);
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(Bank)).Status);
        var back = await browser.AgreeAtBankAsync(palm, "palm");

        // An answer of one bank, as if it came from the other: under its name, at its page, or both.
        Assert.Equal("link-over", (await browser.ComeBackAsync(back, ("iss", Bank.Address.AbsoluteUri))).Problem);
        back = await browser.AgreeAtBankAsync(palm, "palm", Linking.UseAccount);
        Assert.Equal("link-over", (await browser.ComeBackAsync(back, ("connection", "test-banks"))).Problem);
        back = await browser.AgreeAtBankAsync(palm, "palm", Linking.UseAccount);
        Assert.Equal("link-over", (await browser.ComeBackAsync(back, ("connection", "test-banks"), ("iss", Bank.Address.AbsoluteUri))).Problem);
        Assert.Single(await browser.AccountsAsync());

        back = await browser.AgreeAtBankAsync(palm, "palm", Linking.UseAccount);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.ComeBackAsync(back)).Status);
        Assert.Equal(2, (await browser.AccountsAsync()).Length);

        // Its settings don't say that it can do anything.
        var shows = (await browser.GetAsync("/linked-accounts")).Body.EnumerateArray().Select(account => account.GetProperty("showsBalance").GetBoolean());
        Assert.Equal([true, false], shows);
    }

    [Fact]
    public async Task No_address_has_anything_personal_in_it()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var page = await _browser.GoToBankAsync(Bank);
        Assert.Equal(["client_id", "request_uri"], Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(page.Visited[0].Query).Keys);

        page = await (await page.TapAsync(Linking.OpenAccount)).TapAsync(Linking.Agree);

        var (name, account) = await AtTheBankAsync(number);
        Assert.True(page.Visited.Count >= 5);
        Assert.All(page.Visited, address =>
        {
            var text = WebUtility.UrlDecode(address.AbsoluteUri);
            Assert.All([number[^7..], account, name.Split(' ')[0]], personal => Assert.DoesNotContain(personal, text, StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task Whoever_does_not_agree_gets_no_link_and_the_bank_keeps_none()
    {
        var number = await _browser.SignUpWithNewNumberAsync();

        var page = await (await (await _browser.GoToBankAsync(Bank)).TapAsync(Linking.OpenAccount)).TapAsync(Linking.Cancel);
        var answer = await _browser.ComeBackAsync(page.Address);

        Assert.Equal((HttpStatusCode.BadRequest, "link-cancelled"), (answer.Status, answer.Problem));
        Assert.Empty(await _browser.AccountsAsync());
        Assert.Equal("0", await LinksAtTheBankAsync(number));
    }

    [Theory]
    [InlineData("phone_number = '+963955' || right(phone_number, 6)", "other-phone")]
    [InlineData("born_on = current_date - interval '18 years' + interval '1 day'", "too-young")]
    public async Task The_bank_has_to_know_the_person_by_the_same_number_and_as_an_adult(string change, string problem)
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var chosen = await (await _browser.GoToBankAsync(Bank)).TapAsync(Linking.OpenAccount);
        var person = await server.AskAsync($"update core.people set {change} where phone_number = '{number}' returning id", CoreBooks);

        var answer = await _browser.ComeBackAsync((await chosen.TapAsync(Linking.Agree)).Address);

        Assert.Equal((HttpStatusCode.BadRequest, problem), (answer.Status, answer.Problem));
        Assert.Empty(await _browser.AccountsAsync());
        Assert.Equal("null", (await _browser.GetAsync("/me")).Body.GetProperty("name").GetRawText());
        // The bank is told that Payzo doesn't use what the person allowed.
        Assert.Equal("0", await server.AskAsync($"select count(*) from core.links join core.accounts on number = account_number where person_id = '{person}'", CoreBooks));
    }

    [Fact]
    public async Task Somebody_who_is_18_today_can_link_and_a_bank_may_keep_the_age_to_itself()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var chosen = await (await _browser.GoToBankAsync(Bank)).TapAsync(Linking.OpenAccount);
        await server.AskAsync($"update core.people set born_on = current_date - interval '18 years' where phone_number = '{number}'", CoreBooks);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ComeBackAsync((await chosen.TapAsync(Linking.Agree)).Address)).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank, "cloud")).Status);
        Assert.Equal("", await server.AskAsync($"select born_on from core.people where phone_number = '{number}' and bank = 'cloud'", CoreBooks));
    }

    [Fact]
    public async Task One_person_has_one_Payzo_account_also_after_changing_their_number()
    {
        var oldNumber = await _browser.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank)).Status);
        var second = new Browser(server.Http);
        var newNumber = await second.SignUpWithNewNumberAsync();
        await server.AskAsync($"update core.people set phone_number = '{newNumber}' where phone_number = '{oldNumber}'", CoreBooks);

        var answer = await second.LinkAsync(Bank, account: Linking.UseAccount);

        Assert.Equal((HttpStatusCode.Conflict, "already-on-payzo"), (answer.Status, answer.Problem));
        Assert.Empty(await second.AccountsAsync());
        // The first account keeps what it has, also at the bank.
        Assert.Single(await _browser.AccountsAsync());
        Assert.Equal("1", await LinksAtTheBankAsync(newNumber));
    }

    [Fact]
    public async Task One_Payzo_account_belongs_to_one_person_of_a_bank()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank)).Status);
        // The bank gives the number to somebody else, who then opens an account.
        await server.AskAsync($"update core.people set phone_number = 'gone-{number}' where phone_number = '{number}'", CoreBooks);

        var answer = await _browser.LinkAsync(Bank);

        Assert.Equal((HttpStatusCode.Conflict, "another-person"), (answer.Status, answer.Problem));
        Assert.Single(await _browser.AccountsAsync());
        Assert.Equal("0", await LinksAtTheBankAsync(number)); // the bank has forgotten what the other person allowed
    }

    /// <summary>The limit counts the accounts at all banks together, and each bank shows only its own.</summary>
    [Fact]
    public async Task Somebody_with_all_their_test_accounts_at_one_bank_finds_the_way_back_from_another()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        for (var i = 0; i < 4; i++)
        {
            Assert.NotNull(await Bank.AtTheCounterAsync(counter => counter.OpenAsync("jasmine", number, TestContext.Current.CancellationToken)));
        }

        var page = await _browser.GoToBankAsync(Bank, "cloud");

        Assert.Contains("فتحت 4 حسابات تجريبية، كلها في بنوك أخرى", page.Text, StringComparison.Ordinal);
        Assert.Equal([Linking.Cancel], page.Buttons);
        Assert.Equal("link-cancelled", (await _browser.ComeBackAsync((await page.TapAsync(Linking.Cancel)).Address)).Problem);
    }

    [Fact]
    public async Task Whoever_leaves_the_bank_before_choosing_an_account_can_come_again()
    {
        await _browser.SignUpWithNewNumberAsync();

        var back = await (await _browser.GoToBankAsync(Bank)).TapAsync(Linking.Cancel);

        Assert.Equal("link-cancelled", (await _browser.ComeBackAsync(back.Address)).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank)).Status);
    }

    /// <summary>The person has agreed, and then the bank is silent before Payzo knows everything.</summary>
    [Fact]
    public async Task What_the_bank_gave_goes_back_when_the_link_fails_after_that()
    {
        // It says where everything is, like the real one, and has nothing else. So only the question about the number,
        // which Payzo asks last and at this address, gets no answer.
        using var client = Bank.NewClient();
        var signpost = WebApplication.CreateSlimBuilder();
        signpost.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listener => listener.UseHttps(
            X509Certificate2.CreateFromPemFile(TestBankServer.FileOf("tls.crt"), TestBankServer.FileOf("tls.key")))));
        await using var halfABank = signpost.Build();
        halfABank.MapGet("/.well-known/openid-configuration", () => client.GetFromJsonAsync<JsonElement>(".well-known/openid-configuration"));
        await halfABank.StartAsync(TestContext.Current.CancellationToken);
        await using var copy = server.Start(settings: ("Banks:Gateways:0:ServerAddress", $"{halfABank.Urls.Single().Replace("127.0.0.1", "localhost", StringComparison.Ordinal)}/"));
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var back = await browser.AgreeAtBankAsync(Bank);
        Assert.Equal("1", await LinksAtTheBankAsync(number));

        var answer = await browser.ComeBackAsync(back);

        Assert.Equal((HttpStatusCode.FailedDependency, "bank-silent"), (answer.Status, answer.Problem));
        Assert.Equal("0", await LinksAtTheBankAsync(number));
    }

    [Fact]
    public async Task Two_accounts_of_one_person_can_be_linked_and_the_same_one_again_only_renews_it()
    {
        var number = await _browser.SignUpWithNewNumberAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank, account: Linking.UseAccount)).Status);
        Assert.Single(await _browser.AccountsAsync());
        Assert.Equal("1", await LinksAtTheBankAsync(number)); // the bank has forgotten the first permission

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(Bank, account: "افتح حساباً تجريبياً آخر")).Status);
        Assert.Equal(2, (await _browser.AccountsAsync()).Distinct().Count());
    }

    /// <summary>Whoever finds a phone that is open could otherwise link a bank account of their own to it.</summary>
    [Fact]
    public async Task A_link_begins_only_with_an_approval_for_exactly_that_and_one_approval_begins_one()
    {
        await _browser.SignUpWithNewNumberAsync();
        Assert.Equal((HttpStatusCode.Forbidden, "approval-needed"), await BeginAsync(_browser));
        await _browser.ApproveAsync("changePin");
        Assert.Equal((HttpStatusCode.Forbidden, "approval-needed"), await BeginAsync(_browser));

        await _browser.ApproveAsync("linkAccount");
        Assert.Equal((HttpStatusCode.Forbidden, "approval-needed"), await BeginAsync(_browser.Copy())); // a thief with the cookie, but not the approval
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => BeginAsync(_browser.Same())));

        Assert.Equal(1, answers.Count(answer => answer == (HttpStatusCode.OK, null)));
        Assert.Equal(3, answers.Count(answer => answer == (HttpStatusCode.Forbidden, "approval-needed")));

        static async Task<(HttpStatusCode, string?)> BeginAsync(Browser browser) =>
            await browser.PostAsync("/bank-links", new { bankId = "jasmine" }) is var answer ? (answer.Status, answer.Problem) : default;
    }

    /// <summary>The phone locks after five minutes, and somebody may need longer at the bank.</summary>
    [Fact]
    public async Task Whoever_comes_back_to_a_locked_phone_unlocks_it_and_the_link_goes_on()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var back = await _browser.AgreeAtBankAsync(Bank);
        await server.AskAsync($"update accounts.sessions set active_at = null where customer_id = '{await server.IdOfAsync(number)}'");

        Assert.Equal((HttpStatusCode.Forbidden, "locked"), await _browser.ComeBackAsync(back) is var locked ? (locked.Status, locked.Problem) : default);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.UnlockAsync()).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ComeBackAsync(back)).Status);
        Assert.Single(await _browser.AccountsAsync());
    }

    [Fact]
    public async Task Somebody_else_cannot_use_an_answer_and_it_is_not_used_up_by_trying()
    {
        await _browser.SignUpWithNewNumberAsync();
        var back = await _browser.AgreeAtBankAsync(Bank);

        // A victim who was sent the address, once as they are, and once with everything of the attacker but the session.
        var victim = new Browser(server.Http);
        await victim.SignUpWithNewNumberAsync();
        Assert.Equal("link-over", (await victim.ComeBackAsync(back)).Problem);
        foreach (var (name, value) in _browser.Cookies.Where(cookie => cookie.Key != Browser.SessionCookie))
        {
            victim.Cookies[name] = value;
        }

        var answer = await victim.ComeBackAsync(back);
        Assert.Equal((HttpStatusCode.BadRequest, "link-over"), (answer.Status, answer.Problem));
        Assert.Empty(await victim.AccountsAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await new Browser(server.Http).ComeBackAsync(back)).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ComeBackAsync(back)).Status);
    }

    [Fact]
    public async Task An_answer_counts_only_in_the_browser_that_started_it()
    {
        await _browser.SignUpWithNewNumberAsync();
        var back = await _browser.AgreeAtBankAsync(Bank);
        var cookie = Assert.Single(_browser.Cookies.Keys, name => name.StartsWith("__Host-Http-payzo-bank-link.", StringComparison.Ordinal));

        // The same customer on another phone.
        var other = _browser.Copy();
        other.Cookies.Remove(cookie);

        Assert.Equal("link-over", (await other.ComeBackAsync(back)).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ComeBackAsync(back)).Status);
        Assert.DoesNotContain(cookie, _browser.Cookies.Keys);
    }

    [Theory]
    [InlineData("state", "nonsense")]
    [InlineData("state", null)]
    [InlineData("iss", "https://evil.example/")]
    [InlineData("iss", null)]
    [InlineData("code", "nonsense")]
    [InlineData("code", null)]
    public async Task An_answer_that_somebody_changed_does_not_count(string part, string? value)
    {
        await _browser.SignUpWithNewNumberAsync();
        var back = await _browser.AgreeAtBankAsync(Bank);

        Assert.Equal("link-over", (await _browser.ComeBackAsync(back, (part, value))).Problem);
        Assert.Empty(await _browser.AccountsAsync());
    }

    [Fact]
    public async Task The_answer_of_one_link_does_not_fit_another_one_of_the_same_person()
    {
        await _browser.SignUpWithNewNumberAsync();
        var first = await _browser.AgreeAtBankAsync(Bank);
        var second = await _browser.AgreeAtBankAsync(Bank, account: Linking.UseAccount);
        var codeOfFirst = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(first.Query)["code"].ToString();

        Assert.Equal("link-over", (await _browser.ComeBackAsync(second, ("code", codeOfFirst))).Problem);
        Assert.Empty(await _browser.AccountsAsync());
    }

    [Fact]
    public async Task An_answer_that_arrives_twice_at_the_same_moment_links_once_and_breaks_nothing()
    {
        await _browser.SignUpWithNewNumberAsync();
        var back = await _browser.AgreeAtBankAsync(Bank);

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _browser.Copy().ComeBackAsync(back)));

        Assert.Equal([null, "link-over", "link-over", "link-over", "link-over"], answers.Select(answer => answer.Problem).Order(StringComparer.Ordinal));
        Assert.Single(await _browser.AccountsAsync());
    }

    [Fact]
    public async Task A_bank_that_does_not_answer_is_said_so_in_time()
    {
        // One that nobody can connect to, and one that takes the call and says nothing.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        foreach (var address in (string[])["https://127.0.0.1:1/", $"https://{silent.LocalEndpoint}/"])
        {
            await using var copy = server.Start(settings: [("Banks:Gateways:0:ServerAddress", address), ("Banks:Patience", "00:00:01")]);
            var browser = new Browser(copy.Http);
            await browser.SignUpWithNewNumberAsync();
            await browser.ApproveAsync("linkAccount");

            var answer = await browser.PostAsync("/bank-links", new { bankId = "jasmine" }).WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);

            Assert.Equal((HttpStatusCode.FailedDependency, "bank-silent"), (answer.Status, answer.Problem));
        }
    }

    [Fact]
    public async Task Payzo_talks_only_to_the_server_that_its_settings_name()
    {
        await using var copy = server.Start(settings: ("Banks:Gateways:0:Certificate", KeysTests.NewCertificate(subject: "CN=somebody else local-only")));
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();
        await browser.ApproveAsync("linkAccount");

        Assert.Equal("bank-silent", (await browser.PostAsync("/bank-links", new { bankId = "jasmine" })).Problem);
    }

    [Fact]
    public async Task One_customer_starts_only_so_many_links()
    {
        await using var copy = server.Start(settings: ("Banks:MostLinksAnHour", "2"));
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();

        Assert.Equal("unknown-bank", (await browser.PostAsync("/bank-links", new { bankId = "a-real-one" })).Problem);
        var trying = new List<Browser>();
        for (var i = 0; i < 5; i++)
        {
            await browser.ApproveAsync("linkAccount");
            trying.Add(browser.Same()); // each with an approval of its own
        }

        var answers = await Task.WhenAll(trying.Select(one => one.PostAsync("/bank-links", new { bankId = "jasmine" })));

        Assert.Equal(2, answers.Count(answer => answer.Status == HttpStatusCode.OK));
        var refused = answers.First(answer => answer.Status != HttpStatusCode.OK);
        Assert.Equal("too-many-links", refused.Problem);
        Assert.Equal("\"bank-links\";q=2;w=3600", refused.Headers.GetValues("RateLimit-Policy").Single());
        Assert.StartsWith("\"bank-links\";r=0;t=", refused.Headers.GetValues("RateLimit").Single(), StringComparison.Ordinal);
        Assert.InRange(int.Parse(refused.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture), 1, 3600);
    }

    /// <summary>What the bank has in its books about the person with this number.</summary>
    private async Task<(string Name, string Account)> AtTheBankAsync(string number)
    {
        var found = await server.AskAsync($"select name || '/' || number from core.people join core.accounts on person_id = id where phone_number = '{number}'", CoreBooks);
        return (found.Split('/')[0], found.Split('/')[1]);
    }

    private Task<string> LinksAtTheBankAsync(string number) => server.AskAsync(
        $"select count(*) from core.links join core.accounts on number = account_number join core.people on people.id = person_id where phone_number = '{number}'", CoreBooks);
}
