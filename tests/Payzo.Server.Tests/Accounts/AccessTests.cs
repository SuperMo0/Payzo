using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Payzo.Server.Tests.Accounts;

/// <summary>Who may call the API: only signed-in people, and only from our own pages.</summary>
public sealed class AccessTests(PayzoServer server)
{
    /// <summary>What everybody may call. Think twice before adding a line.</summary>
    private static readonly string[] OpenToEverybody =
    [
        "DELETE /api/v1/session",
        "GET /api/v1/developer/inbox", // only on a developer's own computer
        "GET /api/v1/sign-in",
        "GET /api/v1/welcome",
        "POST /api/v1/session",
        "POST /api/v1/sign-in",
        "POST /api/v1/sign-in/code",
        "POST /api/v1/sign-in/code/check",
        "POST /api/v1/sign-in/new-code",
        "POST /api/v1/sign-up",
    ];

    [Fact]
    public void Only_the_endpoints_in_this_list_are_open_to_everybody()
    {
        string[] open =
        [
            .. from endpoint in server.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            let address = "/" + endpoint.RoutePattern.RawText!.TrimStart('/')
            where !address.StartsWith("/health", StringComparison.Ordinal)
            where endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || endpoint.Metadata.GetMetadata<IAuthorizeData>() is null
            select $"{endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods[0]} {address}",
        ];

        Assert.Equal(OpenToEverybody, open.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Everything_else_needs_somebody_who_is_signed_in()
    {
        var answer = await new Browser(server.Http).GetAsync("/me");

        Assert.Equal(HttpStatusCode.Unauthorized, answer.Status);
        Assert.Equal(401, answer.Body.GetProperty("status").GetInt32());
    }

    public static TheoryData<string, string> ChangesWithACookie => new(
        OpenToEverybody.Where(endpoint => !endpoint.StartsWith("GET", StringComparison.Ordinal))
            .Select(endpoint => endpoint.Replace("/api/v1", "", StringComparison.Ordinal).Split(' '))
            .Select(parts => (parts[0], parts[1])));

    [Theory]
    [MemberData(nameof(ChangesWithACookie))]
    public async Task Another_site_cannot_use_a_persons_cookies(string method, string address)
    {
        var browser = new Browser(server.Http);
        await browser.SignUpWithNewNumberAsync();
        var body = new { phone = Browser.NewNumber(), code = "123456", pin = Browser.Pin, isAdult = true };

        foreach (var (name, value) in ((string, string)[])[("Sec-Fetch-Site", "cross-site"), ("Sec-Fetch-Site", "same-site"), ("Origin", "https://evil.example")])
        {
            var tricked = browser.Copy();
            tricked.Headers[name] = value;
            var answer = await tricked.SendAsync(new HttpMethod(method), address, body);
            Assert.Equal((HttpStatusCode.Forbidden, "from-another-site"), (answer.Status, answer.Problem));
        }

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await browser.RenewAsync()).Status);
    }

    [Fact]
    public async Task Our_own_pages_can_use_them()
    {
        var browser = new Browser(server.Http);
        await browser.SignUpWithNewNumberAsync();

        browser.Headers["Sec-Fetch-Site"] = "same-origin";
        browser.Headers["Origin"] = "https://payzo.example"; // a proxy in front speaks HTTPS, and we don't notice
        Assert.Equal(HttpStatusCode.OK, (await browser.RenewAsync()).Status);

        // An older browser, which sends no Sec-Fetch-Site.
        browser.Headers.Remove("Sec-Fetch-Site");
        browser.Headers["Origin"] = server.Http.BaseAddress!.GetLeftPart(UriPartial.Authority);
        Assert.Equal(HttpStatusCode.OK, (await browser.RenewAsync()).Status);
    }

    [Fact]
    public async Task The_developer_inbox_answers_only_on_the_computer_itself()
    {
        var browser = new Browser(server.Http);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/developer/inbox")).Status);

        browser.Headers["Host"] = "payzo.example";
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/developer/inbox")).Status);
    }
}
