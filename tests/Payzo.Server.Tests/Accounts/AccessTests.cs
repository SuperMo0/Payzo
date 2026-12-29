using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Tests.Banks;
using Payzo.Server.Tests.Payments;
using StackExchange.Redis;

namespace Payzo.Server.Tests.Accounts;

/// <summary>Who may call the API: only signed-in people, and only from our own pages.</summary>
public sealed class AccessTests(PayzoServer server)
{
    /// <summary>What everybody may call. Think twice before adding a line.</summary>
    private static readonly string[] OpenToEverybody =
    [
        "GET /api/v1/bank-keys", // the public halves of the keys that sign Payzo's messages
        "GET /api/v1/session", // says only whether this phone is signed in, whether it is locked, and whether Face ID is on
        "GET /api/v1/sign-in",
        "GET /api/v1/sign-in/bot-check",
        "GET /api/v1/welcome",
        "POST /api/v1/bank-messages/{connection}", // counts only with the signature of this bank
        "POST /api/v1/sign-in",
        "POST /api/v1/sign-in/code",
        "POST /api/v1/sign-in/code/check",
        "POST /api/v1/sign-in/new-code",
        "POST /api/v1/sign-up",
        "POST /api/v1/telegram/reports", // counts only with Telegram's signature
    ];

    /// <summary>What a signed-in person can do before they unlock. Nothing here may say who they are.</summary>
    private static readonly string[] OpenWhileLocked =
    [
        "DELETE /api/v1/session",
        "POST /api/v1/session/unlock",
        "POST /api/v1/session/unlock/options",
    ];

    /// <summary>Everything that changes something, with a body that is right in every way.</summary>
    public static TheoryData<string, string, string?> Changes => new()
    {
        { "DELETE", "/me/passkey", null },
        { "DELETE", "/notifications/email", null },
        { "DELETE", "/notifications/email/new", null },
        { "DELETE", "/notifications/phone", null },
        { "DELETE", "/session", null },
        { "POST", "/account-removals", """{ "account": "01938f00-0000-7000-8000-000000000001", "pin": "481516" }""" },
        { "POST", "/account-removals/options", """{ "account": "01938f00-0000-7000-8000-000000000001" }""" },
        { "POST", "/approvals", """{ "for": "changePin", "pin": "481516" }""" },
        { "POST", "/approvals/options", """{ "for": "changePin" }""" },
        { "POST", "/bank-links", """{ "bankId": "jasmine" }""" },
        { "POST", "/bank-links/answer", """{ "connection": "test-banks", "code": "a", "state": "b", "iss": "c" }""" },
        { "POST", "/bank-messages/{connection}", "a.b.c" },
        { "POST", "/me/passkey", """{ "passkey": {} }""" },
        { "POST", "/me/passkey/options", null },
        { "POST", "/notifications/email/code/check", """{ "code": "123456" }""" },
        { "POST", "/notifications/email/new-code", null },
        { "POST", "/notifications/email/options", """{ "address": "somebody@mail.example" }""" },
        { "POST", "/payment-intents", """{ "fromAccountId": "019b0000-0000-7000-8000-000000000001", "phone": "0944123456", "amount": 100 }""" },
        { "POST", "/payments", """{ "intentId": "019b0000-0000-7000-8000-000000000001", "pin": "481516" }""" },
        { "POST", "/payments/options", """{ "intentId": "019b0000-0000-7000-8000-000000000001" }""" },
        { "POST", "/qr-code", null },
        { "POST", "/receiving-account/options", """{ "account": "01938f00-0000-7000-8000-000000000001" }""" },
        { "POST", "/recipients/scan", """{ "code": "000201" }""" },
        { "POST", "/recipients/search", """{ "phone": "0944123456" }""" },
        { "POST", "/session/activity", null },
        { "POST", "/session/unlock", """{ "pin": "481516" }""" },
        { "POST", "/session/unlock/options", null },
        { "POST", "/sign-in", """{ "pin": "481516" }""" },
        { "POST", "/sign-in/code", """{ "phone": "0944123456", "botCheck": "unread" }""" },
        { "POST", "/sign-in/code/check", """{ "code": "123456" }""" },
        { "POST", "/sign-in/new-code", """{ "botCheck": "unread" }""" },
        { "POST", "/sign-up", """{ "isAdult": true, "pin": "481516" }""" },
        { "POST", "/telegram/reports", "{}" },
        { "PUT", "/me/passkey", """{ "passkey": {} }""" },
        { "PUT", "/me/pin", """{ "pin": "730264" }""" },
        { "PUT", "/notifications", """{ "moneyReceived": true, "moneyReturned": true }""" },
        { "PUT", "/notifications/email", """{ "address": "somebody@mail.example", "pin": "481516" }""" },
        { "PUT", "/notifications/email/receipts", """{ "isOn": true }""" },
        { "PUT", "/notifications/language", """{ "language": "en" }""" },
        { "PUT", "/notifications/phone", """{ "pushKey": "a", "subscription": { "endpoint": "https://fcm.googleapis.com/a", "keys": { "p256dh": "a", "auth": "b" } } }""" },
        { "PUT", "/receiving-account", """{ "account": "01938f00-0000-7000-8000-000000000001", "pin": "481516" }""" },
    };

    [Fact]
    public void Only_the_endpoints_in_this_list_are_open_to_everybody()
    {
        var open = EndpointsOf(server.Services)
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null || endpoint.Metadata.GetMetadata<IAuthorizeData>() is null)
            .Select(NameOf);

        Assert.Equal(OpenToEverybody, open.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Everything_else_needs_somebody_who_is_signed_in()
    {
        var answer = await new Browser(server.Http).GetAsync("/me");

        Assert.Equal(HttpStatusCode.Unauthorized, answer.Status);
        Assert.Equal(401, answer.Body.GetProperty("status").GetInt32());
    }

    /// <summary>Whatever a later ticket adds is locked too, unless somebody puts it into the list.</summary>
    [Fact]
    public async Task While_the_app_is_locked_only_the_endpoints_in_this_list_answer()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        await using var otherCopy = server.Start(clock);
        var phone = new Browser(copy.Http);
        await phone.SignUpWithNewNumberAsync();
        clock.Advance(TimeSpan.FromMinutes(5));

        var answering = new List<string>();
        foreach (var endpoint in EndpointsOf(server.Services).Select(NameOf).Except(OpenToEverybody).Order(StringComparer.Ordinal))
        {
            var (method, address) = endpoint.Replace("{id:guid}", $"{Guid.NewGuid()}", StringComparison.Ordinal).Split(" /api/v1") is [var left, var right]
                ? (new HttpMethod(left), right) : default;
            foreach (var http in (HttpClient[])[copy.Http, otherCopy.Http])
            {
                // Each with a cookie of its own, because one of these signs out.
                var answer = await phone.Copy(http).SendAsync(method, address);
                if (answer is not { Status: HttpStatusCode.Forbidden, Problem: "locked" })
                {
                    answering.Add(endpoint);
                    break;
                }
            }

            if (address == "/session")
            {
                phone = new Browser(copy.Http);
                await phone.SignUpWithNewNumberAsync();
                clock.Advance(TimeSpan.FromMinutes(5));
            }
        }

        Assert.Equal(OpenWhileLocked, answering);
    }

    [Fact]
    public void Every_endpoint_that_changes_something_is_tried_from_another_site()
    {
        var changing = EndpointsOf(server.Services).Select(NameOf).Where(endpoint => !endpoint.StartsWith("GET ", StringComparison.Ordinal));

        Assert.Equal(changing.Order(StringComparer.Ordinal), Changes.Select(change => $"{change.Data.Item1} /api/v1{change.Data.Item2}"));
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Another_site_cannot_use_a_persons_cookies(string method, string address, string? body)
    {
        var browser = new Browser(server.Http);
        await browser.SignUpWithNewNumberAsync();
        await browser.AskForCodeAsync(Browser.NewNumber()); // so the cookie of a sign-in is there too

        foreach (var (name, value) in ((string, string)[])[("Sec-Fetch-Site", "cross-site"), ("Sec-Fetch-Site", "same-site"), ("Origin", "https://evil.example")])
        {
            var tricked = browser.Copy();
            tricked.Headers[name] = value;

            // The check comes before anybody reads the request, so nothing about the body matters.
            foreach (var sent in (string?[])[body, null, "nonsense", """{ "unknown": 1 }"""])
            {
                using var content = sent is null ? null : new StringContent(sent, Encoding.UTF8, "application/json");
                var answer = await tricked.SendAsync(new HttpMethod(method), address, content);
                Assert.Equal((HttpStatusCode.Forbidden, "from-another-site"), (answer.Status, answer.Problem));
            }
        }

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/me")).Status);
        Assert.Equal("code", (await browser.GetAsync("/sign-in")).Step);
    }

    [Fact]
    public async Task Our_own_pages_can_use_them()
    {
        var browser = new Browser(server.Http);
        await browser.SignUpWithNewNumberAsync();

        browser.Headers["Sec-Fetch-Site"] = "same-origin";
        browser.Headers["Origin"] = "https://payzo.example"; // a proxy in front speaks HTTPS, and we don't notice
        Assert.Equal("code", (await browser.AskForCodeAsync(Browser.NewNumber())).Step);

        // An older browser, which sends no Sec-Fetch-Site.
        browser.Headers.Remove("Sec-Fetch-Site");
        browser.Headers["Origin"] = server.Http.BaseAddress!.GetLeftPart(UriPartial.Authority);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SignOutAsync()).Status);
    }

    /// <summary>
    /// Another site can make a browser open any address, and our cookies go along with a <c>GET</c> that somebody taps
    /// on. This compares everything that is kept about a person before and after. It can't see what an endpoint would do
    /// with other values in its address.
    /// </summary>
    [Fact]
    public async Task No_GET_changes_anything()
    {
        // Its clock stands still, so that the time of the last visit does too. It is a little ahead, because the bank takes
        // no message whose time is far from its own.
        await using var copy = server.Start(new FakeTimeProvider(DateTimeOffset.UtcNow.AddSeconds(5)), server.RedisOfItsOwn);
        var browser = new Browser(copy.Http);
        var id = await server.IdOfAsync(await browser.SignUpWithNewNumberAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank)).Status);
        var account = (await browser.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetGuid();
        var payer = new Person(browser, Phone: "", Name: "", account, AccountNumber: "");
        var recipient = await server.NewPersonAsync();
        var intent = await payer.IntentAsync(recipient, 100);
        var payment = (await payer.ApproveAsync(intent)).Body.GetProperty("id").GetGuid();
        await payer.UntilAsync(payment, "completed"); // from here on, nobody takes care of it any more
        await browser.AskForCodeAsync(Browser.NewNumber());
        var before = await EverythingAboutAsync(id, copy);
        Assert.Contains(before, line => line.Contains("last_used_at", StringComparison.Ordinal));
        Assert.Contains(before, line => line.StartsWith("sign-in:", StringComparison.Ordinal));

        foreach (var address in EndpointsOf(server.Services).Select(NameOf).Where(endpoint => endpoint.StartsWith("GET ", StringComparison.Ordinal)))
        {
            var opened = address["GET /api/v1".Length..]
                .Replace("/linked-accounts/{id:guid}", $"/linked-accounts/{account}", StringComparison.Ordinal)
                .Replace("/payment-intents/{id:guid}", $"/payment-intents/{intent}", StringComparison.Ordinal)
                .Replace("/payments/{id:guid}", $"/payments/{payment}", StringComparison.Ordinal);
            Assert.DoesNotContain("{", opened, StringComparison.Ordinal); // it needs a value here
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(opened)).Status);
        }

        Assert.Equal(before, await EverythingAboutAsync(id, copy));
    }

    [Fact]
    public async Task The_developer_inbox_exists_only_on_a_developers_computer_and_answers_only_there()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await new Browser(server.Http).GetAsync("/developer/inbox")).Status);

        await using var local = server.StartForDeveloper();
        var browser = new Browser(local.Http);
        var number = Browser.NewNumber();
        Assert.Equal("code", (await browser.AskForCodeAsync(number)).Step);
        var inbox = await browser.GetAsync("/developer/inbox");
        var message = Assert.Single(inbox.Body.EnumerateArray(), message => message.GetProperty("phone").GetString() == number);
        Assert.Equal("choosePin", (await browser.CheckCodeAsync(message.GetProperty("code").GetString()!)).Step);
        Assert.Empty(Browser.CodesOf(number)); // nothing went to Telegram

        browser.Headers["Host"] = "payzo.example";
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/developer/inbox")).Status);
    }

    private static IEnumerable<RouteEndpoint> EndpointsOf(IServiceProvider services) =>
        services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => !endpoint.RoutePattern.RawText!.TrimStart('/').StartsWith("health", StringComparison.Ordinal));

    private static string NameOf(RouteEndpoint endpoint) =>
        $"{endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods.Single()} /{endpoint.RoutePattern.RawText!.TrimStart('/')}";

    /// <summary>Every row in the database that names this customer, and all that this copy keeps in Redis.</summary>
    private async Task<string[]> EverythingAboutAsync(Guid id, PayzoServer.RunningServer copy)
    {
        var tables = await server.AskAsync(
            """
            select string_agg(format('select to_jsonb(t)::text as line from %I.%I t', schemaname, tablename), ' union all ')
            from pg_tables where schemaname not in ('pg_catalog', 'information_schema')
            """);
        var rows = await server.AskAsync($"select string_agg(line, E'\n' order by line) from ({tables}) all_rows where line like '%{id}%'");

        var redis = copy.Services.GetRequiredService<IConnectionMultiplexer>();
        var store = redis.GetDatabase();
        var kept = new List<string>();
        await foreach (var key in redis.GetServers()[0].KeysAsync(store.Database))
        {
            if (key.ToString().StartsWith("rate-limit:balances:", StringComparison.Ordinal))
            {
                continue; // only counts how often the bank was asked
            }

            kept.Add($"{key} {Convert.ToHexString((await store.KeyDumpAsync(key))!)}");
        }

        return [.. rows.Split('\n'), .. kept.Order(StringComparer.Ordinal)];
    }
}
