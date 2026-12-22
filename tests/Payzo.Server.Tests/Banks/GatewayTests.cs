using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using OpenIddict.Quartz;
using Payzo.Server.Tests.Accounts;
using Quartz;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The gateway against partners that don't keep to the rules, or aren't who they say. These tests speak its protocol
/// themselves, because Payzo's own client would never do such things.
/// </summary>
public sealed class GatewayTests(PayzoServer server)
{
    private const string ReturnTo = $"{TestBankServer.ReturnTo}/test-banks";
    private const string Verifier = "a-secret-that-only-the-partner-knows-until-it-asks-for-the-token";

    private static readonly string OurCertificate = PayzoServer.BankConnection;

    [Fact]
    public async Task It_says_what_it_can_do_and_nothing_weaker()
    {
        using var client = server.Bank.NewClient();

        var said = await client.GetFromJsonAsync<JsonElement>(".well-known/openid-configuration", TestContext.Current.CancellationToken);

        Assert.True(said.GetProperty("require_pushed_authorization_requests").GetBoolean());
        Assert.True(said.GetProperty("authorization_response_iss_parameter_supported").GetBoolean());
        Assert.True(said.GetProperty("tls_client_certificate_bound_access_tokens").GetBoolean());
        Assert.Equal(["code"], AllOf("response_types_supported"));
        Assert.Equal(["S256"], AllOf("code_challenge_methods_supported"));
        Assert.Equal(["self_signed_tls_client_auth"], AllOf("token_endpoint_auth_methods_supported"));
        Assert.Equal(["account", "fees", "offline_access", "openid", "payments"], AllOf("scopes_supported").Order(StringComparer.Ordinal));

        IEnumerable<string?> AllOf(string name) => said.GetProperty(name).EnumerateArray().Select(value => value.GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("somebody else's")]
    public async Task Nobody_can_ask_in_the_name_of_a_partner_without_its_certificate(string? whose)
    {
        using var client = server.Bank.NewClient(whose is null ? null : X509Certificate2.CreateFromPem(Stranger, Stranger));

        using var pushed = await PushAsync(client);

        Assert.Equal(HttpStatusCode.Unauthorized, pushed.StatusCode);
    }

    [Fact]
    public async Task A_request_has_to_be_pushed_first()
    {
        using var browser = server.Bank.NewClient();
        var address = QueryHelpers.AddQueryString($"{server.Bank.Address}authorize", new Dictionary<string, string?>(Request()));

        var page = await BankPage.OpenAsync(browser, new Uri(address));

        Assert.NotEqual("payzo.example", page.Address.Host);
        Assert.Equal(HttpStatusCode.BadRequest, page.Status);
        Assert.Contains("لم يكتمل الربط", page.Text, StringComparison.Ordinal);
        Assert.Equal(ReturnTo, page.BackLink);
    }

    [Theory]
    [InlineData("redirect_uri", "https://evil.example/")]
    [InlineData("code_challenge", null)]
    [InlineData("code_challenge_method", "plain")]
    [InlineData("response_type", "code id_token")]
    [InlineData("bank", "a-bank-that-is-not-here")]
    [InlineData("bank", null)]
    [InlineData("scope", "openid account everything")]
    public async Task What_a_partner_may_not_ask_for_is_refused_at_once(string name, string? value)
    {
        using var client = server.Bank.NewClient(Ours);

        using var pushed = await PushAsync(client, (name, value));

        Assert.Equal(HttpStatusCode.BadRequest, pushed.StatusCode);
    }

    [Theory]
    [InlineData(55, null)]
    [InlineData(61, "invalid_grant")]
    public async Task A_code_is_worth_nothing_after_a_minute(int seconds, string? error)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var bank = server.Bank.Another(clock);
        using var client = bank.NewClient(Ours);
        var code = await GetCodeAsync(bank, client);

        clock.Advance(TimeSpan.FromSeconds(seconds));

        Assert.Equal(error, (await AskForTokenAsync(client, code)).Error);
    }

    /// <summary>
    /// The copies of the bank share one database, and each cleans it up by its own clock. One that is far ahead would delete
    /// what the others have just given out.
    /// </summary>
    [Fact]
    public async Task A_copy_of_the_bank_with_another_clock_leaves_the_codes_of_the_others_alone()
    {
        using var client = server.Bank.NewClient(Ours);
        var code = await GetCodeAsync(server.Bank, client);

        await using var ahead = server.Bank.Another(new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(40)));
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Null((await AskForTokenAsync(client, code)).Error);
    }

    [Fact]
    public async Task A_code_works_once_and_only_with_the_partners_own_secret()
    {
        using var client = server.Bank.NewClient(Ours);
        var code = await GetCodeAsync(server.Bank, client);
        Assert.Equal("invalid_grant", (await AskForTokenAsync(client, code, verifier: Verifier + "x")).Error);

        code = await GetCodeAsync(server.Bank, client);
        var (_, token) = await AskForTokenAsync(client, code);
        Assert.NotNull(token.Access);
        Assert.Equal("invalid_grant", (await AskForTokenAsync(client, code)).Error);
    }

    [Fact]
    public async Task A_stolen_code_or_token_is_worth_nothing_without_the_certificate()
    {
        using var client = server.Bank.NewClient(Ours);
        using var nobody = server.Bank.NewClient();
        using var stranger = server.Bank.NewClient(X509Certificate2.CreateFromPem(Stranger, Stranger));
        var code = await GetCodeAsync(server.Bank, client);
        Assert.Equal("invalid_client", (await AskForTokenAsync(nobody, code)).Error);
        Assert.Equal("invalid_client", (await AskForTokenAsync(stranger, code)).Error);

        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client));
        foreach (var thief in (HttpClient[])[nobody, stranger])
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(thief, HttpMethod.Get, "userinfo", token.Access));
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(thief, HttpMethod.Post, "phone-match", token.Access));
            Assert.Equal("invalid_client", (await AskForTokenAsync(thief, refreshToken: token.Refresh)).Error);
        }

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "userinfo", token.Access));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Post, "phone-match", token.Access));
    }

    [Fact]
    public async Task A_link_lasts_for_a_year_however_often_it_is_used()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var bank = server.Bank.Another(clock);
        using var client = bank.NewClient(Ours);
        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(bank, client));

        clock.Advance(TimeSpan.FromDays(364));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(client, HttpMethod.Get, "userinfo", token.Access)); // that one was for minutes
        var (_, later) = await AskForTokenAsync(client, refreshToken: token.Refresh);
        clock.Advance(TimeSpan.FromMinutes(1)); // OpenIddict takes a used one for 30 seconds more, even where each use brings a new one
        var (_, again) = await AskForTokenAsync(client, refreshToken: token.Refresh); // the answer before could have got lost
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "userinfo", later.Access));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "userinfo", again.Access));

        clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal("invalid_grant", (await AskForTokenAsync(client, refreshToken: token.Refresh)).Error);
        Assert.Equal("invalid_grant", (await AskForTokenAsync(client, refreshToken: later.Refresh)).Error);
    }

    [Fact]
    public async Task A_link_ends_everywhere_when_its_token_is_given_back()
    {
        using var client = server.Bank.NewClient(Ours);
        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, HttpMethod.Get, "userinfo", token.Access));

        using var given = await client.PostAsync("revoke", Form(("client_id", "payzo"), ("token", token.Refresh)), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, given.StatusCode);
        Assert.Equal("invalid_grant", (await AskForTokenAsync(client, refreshToken: token.Refresh)).Error);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, HttpMethod.Get, "userinfo", token.Access));
    }

    [Fact]
    public async Task The_bank_says_only_whether_a_number_is_the_right_one()
    {
        using var client = server.Bank.NewClient(Ours);
        var number = Browser.NewNumber();
        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client, ("login_hint", number)));

        Assert.Equal("""{"matches":true}""", await AskAboutAsync(number));
        Assert.Equal("""{"matches":false}""", await AskAboutAsync(Browser.NewNumber()));

        using var about = new HttpRequestMessage(HttpMethod.Get, "userinfo") { Headers = { Authorization = new("Bearer", token.Access) } };
        using var person = await client.SendAsync(about, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(number[4..], await person.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        async Task<string> AskAboutAsync(string phone)
        {
            using var question = new HttpRequestMessage(HttpMethod.Post, "phone-match") { Headers = { Authorization = new("Bearer", token.Access) } };
            question.Content = JsonContent.Create(new { phone_number = phone });
            using var answer = await client.SendAsync(question, TestContext.Current.CancellationToken);
            return await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Whoever_may_only_pay_learns_nothing_about_the_person()
    {
        using var client = server.Bank.NewClient(Ours);
        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client, ("scope", "openid offline_access payments")));

        Assert.NotNull(token.Access);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, HttpMethod.Get, "userinfo", token.Access));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, HttpMethod.Post, "phone-match", token.Access));
    }

    /// <summary>What a partner pushes has the phone number in it.</summary>
    [Fact]
    public async Task What_a_partner_asked_for_is_unreadable_in_the_database_and_gone_after_a_day()
    {
        var number = Browser.NewNumber();
        // Both are made on a day of their own, on which no other test makes any. So they can be found again and moved to the past.
        foreach (var (hoursAgo, day) in ((int, int)[])[(25, 40), (23, 50)])
        {
            await using var later = server.Bank.Another(new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(day)));
            using var client = later.NewClient(Ours);
            using var pushed = await PushAsync(client, ("login_hint", number));
            Assert.Equal(HttpStatusCode.Created, pushed.StatusCode);
            Assert.DoesNotContain(number[4..], await pushed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            await server.AskAsync(
                $"""
                update gateway."OpenIddictTokens"
                set creation_date = now() - interval '{hoursAgo} hours', expiration_date = now() - interval '{hoursAgo - 1} hours'
                where creation_date between now() + interval '{day - 1} days' and now() + interval '{day + 1} days'
                """,
                "test_bank_gateway");
            Assert.Equal("1", await CountAsync(hoursAgo));
        }

        Assert.Equal("0", await server.AskAsync($"""select count(*) from gateway."OpenIddictTokens" t where t::text like '%{number[4..]}%'""", "test_bank_gateway"));

        // It runs by itself every hour. This doesn't wait for that.
        var scheduler = await server.Bank.Services.GetRequiredService<ISchedulerFactory>().GetScheduler(TestContext.Current.CancellationToken);
        await scheduler.TriggerJob(OpenIddictQuartzJob.Identity, TestContext.Current.CancellationToken);

        while (await CountAsync(hoursAgo: 25) != "0")
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal("1", await CountAsync(hoursAgo: 23));

        Task<string> CountAsync(int hoursAgo) => server.AskAsync(
            $"""
            select count(*) from gateway."OpenIddictTokens"
            where creation_date between now() - interval '{hoursAgo} hours 10 minutes' and now() - interval '{hoursAgo - 1} hours 50 minutes'
            """,
            "test_bank_gateway");
    }

    [Fact]
    public async Task A_page_that_is_opened_by_itself_leads_back_to_the_only_partner()
    {
        var page = await BankPage.OpenAsync(server.Bank.NewClient(), new Uri(server.Bank.Address, "test-account"));

        Assert.Equal(HttpStatusCode.Unauthorized, page.Status);
        Assert.Equal(ReturnTo, page.BackLink);
    }

    [Fact]
    public async Task A_page_that_waited_too_long_says_what_to_do_and_leads_back()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var bank = server.Bank.Another(clock);
        using var client = bank.NewClient(Ours);
        var page = await (await OpenAsync(bank, client)).TapAsync(Linking.OpenAccount);

        clock.Advance(TimeSpan.FromMinutes(10));
        page = await page.TapAsync(Linking.Agree);

        Assert.Equal(HttpStatusCode.BadRequest, page.Status);
        Assert.Contains("ارجع إلى التطبيق", page.Text, StringComparison.Ordinal);
        Assert.Equal(ReturnTo, page.BackLink);
    }

    /// <summary>Somebody else may hold the phone, so whoever signed in for one link isn't signed in for the next.</summary>
    [Fact]
    public async Task Every_link_begins_with_a_new_sign_in_at_the_bank()
    {
        using var client = server.Bank.NewClient(Ours);
        using var browser = server.Bank.NewClient();
        var page = await (await OpenAsync(server.Bank, client, browser)).TapAsync(Linking.OpenAccount);
        Assert.Contains(Linking.Agree, page.Buttons);

        await Task.Delay(TimeSpan.FromSeconds(1.1), TestContext.Current.CancellationToken); // a sign-in has only whole seconds
        page = await OpenAsync(server.Bank, client, browser);

        Assert.Equal("/test-account", page.Address.AbsolutePath);
    }

    [Fact]
    public async Task A_browser_may_only_show_the_banks_pages()
    {
        using var browser = server.Bank.NewClient();
        using var page = await browser.GetAsync("authorize", TestContext.Current.CancellationToken);

        var rule = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'none'", rule, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", rule, StringComparison.Ordinal);
        Assert.Contains("form-action 'self' https://payzo.example", rule, StringComparison.Ordinal);
        Assert.Equal("no-referrer", page.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(page.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task One_number_opens_only_a_few_test_accounts_also_with_many_taps_at_once()
    {
        await using var bank = server.Bank.Another(settings: ("TestBank:MostAccounts", "3"));
        var number = Browser.NewNumber();
        Assert.NotNull(await bank.AtTheCounterAsync(counter => counter.OpenAsync("cloud", number, TestContext.Current.CancellationToken)));

        // Nobody gets to look at the books before all eight have come.
        await using var connection = new NpgsqlConnection(server.BankDatabase("test_bank_core", "test_bank_core"));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var gate = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var close = new NpgsqlCommand("lock table core.people in access exclusive mode", connection);
        await close.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        var opening = Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            bank.AtTheCounterAsync(counter => counter.OpenAsync(i % 2 == 0 ? "jasmine" : "cloud", number, TestContext.Current.CancellationToken))));
        const string waiting = "select count(*) from pg_locks where not granted and database = (select oid from pg_database where datname = current_database())";
        while (int.Parse(await server.AskAsync(waiting, "test_bank_core"), System.Globalization.CultureInfo.InvariantCulture) < 8)
        {
            Assert.False(opening.IsCompleted, "They didn't wait for the books.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        await gate.CommitAsync(TestContext.Current.CancellationToken);
        var opened = await opening;

        Assert.Equal(2, opened.Count(account => account is not null));
        Assert.Equal("3", await server.AskAsync($"select count(*) from core.accounts join core.people on id = person_id where phone_number = '{number}'", "test_bank_core"));

        // Both pages say that it is enough, also the one of a bank that got none of the three.
        using var client = bank.NewClient(Ours);
        foreach (var id in (string[])["jasmine", "cloud"])
        {
            var page = await OpenAsync(bank, client, changed: [("login_hint", number), ("bank", id)]);
            Assert.Contains("فتحت 3 حسابات تجريبية", page.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(page.Buttons, button => button.StartsWith(Linking.OpenAccount, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Outside_a_developers_computer_it_refuses_to_start_with_public_keys_or_without_HTTPS()
    {
        var forDevelopment = server.Bank.Services.GetRequiredService<IConfiguration>().GetSection("Gateway");
        (string, string)[] copied =
        [
            .. from name in (string[])["Keys:Signing", "Keys:Encryption", "Partners:0:Id"]
               select ($"Gateway:{name}", forDevelopment[name]!),
            ("Gateway:Partners:0:Certificates:0", KeysTests.ForDevelopment["BankConnection"]!), // the tests have another one
        ];

        var said = server.Bank.RefusesToStartInProduction([.. copied, ("Gateway:PublicAddress", "http://bank.example/")]);

        Assert.Contains("Gateway:Keys:Signing is one of the public ones for a developer's own computer.", said, StringComparison.Ordinal);
        Assert.Contains("Gateway:Keys:Encryption is one of the public ones for a developer's own computer.", said, StringComparison.Ordinal);
        Assert.Contains("Gateway:Partners: a certificate of payzo is one of the public ones", said, StringComparison.Ordinal);
        Assert.Contains("Gateway:PublicAddress has to begin with https.", said, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", said, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bank_that_mixes_up_its_certificates_reads_which_one_is_wrong()
    {
        var rsa = KeysTests.NewCertificate();

        var said = server.Bank.RefusesToStartInProduction(
            ("Gateway:Keys:Signing", rsa), ("Gateway:Keys:Encryption", rsa.Split("-----BEGIN PRIVATE KEY-----")[0]),
            ("Gateway:Partners:0:Id", "an-app"), ("Gateway:Partners:0:Certificates:0", "nonsense"));

        Assert.Contains("Gateway:Keys:Signing comes without an elliptic private key (P-256).", said, StringComparison.Ordinal);
        Assert.Contains("Gateway:Keys:Encryption comes without a private RSA key.", said, StringComparison.Ordinal);
        Assert.Contains("Gateway:Partners: a certificate of an-app is not a certificate in PEM.", said, StringComparison.Ordinal);
    }

    private static X509Certificate2 Ours => X509Certificate2.CreateFromPem(OurCertificate, OurCertificate);

    /// <summary>A good certificate that the gateway doesn't know.</summary>
    private static string Stranger { get; } = KeysTests.NewCertificate(subject: "CN=stranger");

    private static Dictionary<string, string?> Request(params (string Name, string? Value)[] changed)
    {
        var request = new Dictionary<string, string?>
        {
            ["client_id"] = "payzo",
            ["redirect_uri"] = ReturnTo,
            ["response_type"] = "code",
            ["scope"] = "openid offline_access account payments",
            ["bank"] = "jasmine",
            ["state"] = "a-state",
            ["code_challenge"] = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))),
            ["code_challenge_method"] = "S256",
            ["login_hint"] = Browser.NewNumber(),
        };
        foreach (var (name, value) in changed)
        {
            request[name] = value;
        }

        return request.Where(part => part.Value is not null).ToDictionary();
    }

    private static Task<HttpResponseMessage> PushAsync(HttpClient client, params (string Name, string? Value)[] changed) =>
        client.PostAsync("par", new FormUrlEncodedContent(Request(changed)!), TestContext.Current.CancellationToken);

    private static async Task<BankPage> OpenAsync(TestBankServer bank, HttpClient client, HttpClient? browser = null, params (string Name, string? Value)[] changed)
    {
        using var pushed = await PushAsync(client, changed);
        Assert.Equal(HttpStatusCode.Created, pushed.StatusCode);
        var body = await pushed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.InRange(body.GetProperty("expires_in").GetInt32(), 1, 599); // FAPI wants less than ten minutes
        var address = QueryHelpers.AddQueryString($"{bank.Address}authorize", new Dictionary<string, string?>
        {
            ["client_id"] = "payzo",
            ["request_uri"] = body.GetProperty("request_uri").GetString(),
        });
        return await BankPage.OpenAsync(browser ?? bank.NewClient(), new Uri(address));
    }

    private static async Task<string> GetCodeAsync(TestBankServer bank, HttpClient client, params (string Name, string? Value)[] changed)
    {
        var page = await (await (await OpenAsync(bank, client, changed: changed)).TapAsync(Linking.OpenAccount)).TapAsync(Linking.Agree);
        var answer = QueryHelpers.ParseQuery(page.Address.Query);
        Assert.Equal((ReturnTo, "a-state", bank.Address.AbsoluteUri), (page.Address.GetLeftPart(UriPartial.Path), answer["state"].ToString(), answer["iss"].ToString()));
        return answer["code"].ToString();
    }

    private static async Task<(string? Error, (string? Access, string? Refresh) Token)> AskForTokenAsync(
        HttpClient client, string? code = null, string verifier = Verifier, string? refreshToken = null)
    {
        using var form = refreshToken is null
            ? Form(("client_id", "payzo"), ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", ReturnTo), ("code_verifier", verifier))
            : Form(("client_id", "payzo"), ("grant_type", "refresh_token"), ("refresh_token", refreshToken));
        using var response = await client.PostAsync("token", form, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (TextOf("error"), (TextOf("access_token"), TextOf("refresh_token")));

        string? TextOf(string name) => body.TryGetProperty(name, out var value) ? value.GetString() : null;
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, HttpMethod method, string address, string? token)
    {
        using var request = new HttpRequestMessage(method, address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = method == HttpMethod.Post ? JsonContent.Create(new { phone_number = "+963944000000" }) : null;
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static FormUrlEncodedContent Form(params (string Name, string? Value)[] fields) =>
        new(fields.Select(field => KeyValuePair.Create(field.Name, field.Value)));
}
