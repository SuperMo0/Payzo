using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Payzo.Server.Tests.Banks;

/// <summary>A message as the gateway has brought it.</summary>
/// <param name="Kind">What its envelope says it is, such as <c>camt.054.001.08</c>.</param>
/// <param name="Number">The number that the gateway gave it (<c>jti</c>).</param>
/// <param name="Text">The ISO message inside.</param>
internal sealed record Brought(string Jwt, string Kind, string Number, string Text)
{
    /// <summary>What it says, such as "camt.054.001.08 jasmine DBIT 100.00" or "pain.002.001.10 RJCT AM04".</summary>
    public string Says => string.Join(
        " ",
        ((string?[])[Kind, Between("<Svcr><FinInstnId><Othr><Id>"), Between("<CdtDbtInd>"), Between("<Amt Ccy=\"SYP\">"), Between("<TxSts>"), Between("<Rsn><Cd>")]).OfType<string>());

    public string? Line => Between("<AcctSvcrRef>");

    private string? Between(string start) => Text.Split(start) is [_, var rest, ..] ? rest.Split('<')[0] : null;
}

/// <summary>
/// The door of a partner at which the gateway brings what it says by itself. It isn't Payzo's, because a gateway is for others too, and it can answer
/// what Payzo never would.
/// </summary>
internal sealed class PretendPartner : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<Brought> _brought = new();

    private PretendPartner(WebApplication app) => _app = app;

    /// <summary>What the partner says to a message. By itself it takes every one.</summary>
    public Func<Brought, Task<IResult>> Answers { get; set; } = _ => Task.FromResult(Results.NoContent());

    /// <summary>For the gateway's settings.</summary>
    public string Address => $"{_app.Urls.Single()}/news?of=this-bank";

    public static async Task<PretendPartner> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        var partner = new PretendPartner(app);
        app.MapPost("/news", partner.TakeAsync);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return partner;
    }

    /// <summary>What came about one payment, also what the partner didn't take, in the order in which it came.</summary>
    public Brought[] About(string reference) => [.. _brought.Where(one => one.Text.Contains(reference, StringComparison.Ordinal))];

    public static IResult Problem(int status, string name) => Results.Problem(type: $"https://partner.example/problems/{name}", statusCode: status);

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task<IResult> TakeAsync(HttpRequest request)
    {
        Assert.Equal(("application/jwt", "?of=this-bank"), (request.ContentType, request.QueryString.Value));
        using var body = new StreamReader(request.Body);
        var jwt = await body.ReadToEndAsync();
        var (header, payload) = (Part(0), Part(1));
        var message = new Brought(jwt, header.GetProperty("typ").GetString()!.Split("+jwt")[0], payload.GetProperty("jti").GetString()!, payload.GetProperty("message").GetString()!);
        _brought.Enqueue(message);
        return await Answers(message);

        JsonElement Part(int index) => JsonElement.Parse(Base64Url.DecodeFromChars(jwt.Split('.')[index]));
    }
}
