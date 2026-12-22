using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// Speaks the gateway's protocol by itself, with Payzo's keys. Payzo's own client can't do the wrong things that these
/// tests want to see refused.
/// </summary>
internal static class Partner
{
    public const string ReturnTo = $"{TestBankServer.ReturnTo}/test-banks";
    public const string Verifier = "a-secret-that-only-the-partner-knows-until-it-asks-for-the-token";

    public static readonly string OurCertificate = PayzoServer.BankConnection;

    public static X509Certificate2 Ours => X509Certificate2.CreateFromPem(OurCertificate, OurCertificate);

    /// <summary>A good certificate that the gateway doesn't know.</summary>
    public static string Stranger { get; } = KeysTests.NewCertificate(subject: "CN=stranger");

    public static Dictionary<string, string?> Request(params (string Name, string? Value)[] changed)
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

    public static Task<HttpResponseMessage> PushAsync(HttpClient client, params (string Name, string? Value)[] changed) =>
        client.PostAsync("par", new FormUrlEncodedContent(Request(changed)!), TestContext.Current.CancellationToken);

    public static async Task<BankPage> OpenAsync(TestBankServer bank, HttpClient client, HttpClient? browser = null, params (string Name, string? Value)[] changed)
    {
        using var pushed = await PushAsync(client, changed);
        Assert.Equal(HttpStatusCode.Created, pushed.StatusCode);
        var body = await pushed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.InRange(body.GetProperty("expires_in").GetInt32(), 1, 599); // FAPI wants less than ten minutes
        var address = QueryHelpers.AddQueryString($"{bank.Address}authorize", new Dictionary<string, string?>
        {
            ["client_id"] = Request(changed)["client_id"],
            ["request_uri"] = body.GetProperty("request_uri").GetString(),
        });
        return await BankPage.OpenAsync(browser ?? bank.NewClient(), new Uri(address));
    }

    public static async Task<string> GetCodeAsync(TestBankServer bank, HttpClient client, params (string Name, string? Value)[] changed)
    {
        var page = await (await (await OpenAsync(bank, client, changed: changed)).TapAsync(Linking.OpenAccount)).TapAsync(Linking.Agree);
        var answer = QueryHelpers.ParseQuery(page.Address.Query);
        Assert.Equal((ReturnTo, "a-state", bank.Address.AbsoluteUri), (page.Address.GetLeftPart(UriPartial.Path), answer["state"].ToString(), answer["iss"].ToString()));
        return answer["code"].ToString();
    }

    public static async Task<(string? Error, (string? Access, string? Refresh) Token)> AskForTokenAsync(
        HttpClient client, string? code = null, string verifier = Verifier, string? refreshToken = null, string partner = "payzo")
    {
        using var form = refreshToken is null
            ? Form(("client_id", partner), ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", ReturnTo), ("code_verifier", verifier))
            : Form(("client_id", partner), ("grant_type", "refresh_token"), ("refresh_token", refreshToken));
        using var response = await client.PostAsync("token", form, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (TextOf("error"), (TextOf("access_token"), TextOf("refresh_token")));

        string? TextOf(string name) => body.TryGetProperty(name, out var value) ? value.GetString() : null;
    }

    public static async Task<HttpStatusCode> StatusAsync(HttpClient client, HttpMethod method, string address, string? token)
    {
        using var request = new HttpRequestMessage(method, address);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = method == HttpMethod.Post ? JsonContent.Create(new { phone_number = "+963944000000" }) : null;
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    public static FormUrlEncodedContent Form(params (string Name, string? Value)[] fields) =>
        new(fields.Select(field => KeyValuePair.Create(field.Name, field.Value)));
}
