using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Payzo.Server.Modules.Notifications.Sending;

namespace Payzo.Server.Tests.Notifications;

/// <summary>Something that arrived at a push service.</summary>
/// <param name="Json">What is in it, read with the keys of the phone.</param>
/// <param name="Token">What Payzo showed to prove that it comes from Payzo (RFC 8292).</param>
internal sealed record Pushed(string Json, string? Ttl, string? Topic, string? Urgency, JsonElement Token, string Audience)
{
    /// <summary>What the browser shows.</summary>
    public JsonElement Notification => JsonElement.Parse(Json).GetProperty("notification");

    public string Title => Notification.GetProperty("title").GetString()!;

    public string Body => Notification.GetProperty("body").GetString()!;
}

/// <summary>
/// Stands in for Google, Apple and the others who carry notifications to phones, so that no test sends anything to anybody. It follows
/// RFC 8030, 8291 and 8292, and refuses what these don't allow. Payzo believes that it talks to the real ones: it looks at the same
/// names, encrypts its connection and does everything else as always, and only ends up at another computer.
/// </summary>
internal sealed class PretendPushService : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly int _port;
    private readonly string _certificate;
    private readonly ConcurrentDictionary<string, PretendPhone> _phones = [];
    private readonly ConcurrentQueue<string> _connections = new();

    private PretendPushService(WebApplication app, X509Certificate2 certificate) => (_app, _port, _certificate) = (app, new Uri(app.Urls.Single()).Port, certificate.Thumbprint);

    /// <summary>The names that Payzo tried to reach.</summary>
    public string[] Connections => [.. _connections];

    public static async Task<PretendPushService> StartAsync()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=push", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), password: null);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
        var app = builder.Build();
        PretendPushService? service = null;
        app.MapPost("/{**path}", (HttpRequest request, HttpResponse response) => service!.TakeAsync(request, response));
        await app.StartAsync();
        return service = new(app, certificate);
    }

    /// <summary>Leads whatever Payzo sends to phones here.</summary>
    public void Catch(IServiceCollection services) =>
        services.PostConfigure<HttpClientFactoryOptions>(WebPushSender.ClientName, options => options.HttpMessageHandlerBuilderActions.Add(builder =>
        {
            var handler = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
            handler.SslOptions.RemoteCertificateValidationCallback = (_, shown, _, _) => shown?.GetCertHashString() == _certificate;
            handler.ConnectCallback = async (context, cancellationToken) =>
            {
                _connections.Enqueue(context.DnsEndPoint.Host);
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(IPAddress.Loopback, _port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            };
        }));

    /// <summary>A browser that switches notifications on.</summary>
    public PretendPhone NewPhone(string host = "fcm.googleapis.com")
    {
        var phone = new PretendPhone(host);
        _phones[phone.Path] = phone;
        return phone;
    }

    private async Task TakeAsync(HttpRequest request, HttpResponse response)
    {
        if (!_phones.TryGetValue(request.Path.Value!, out var phone))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (phone.Waits is { } wait)
        {
            await wait();
        }

        if (phone.Answers is { } answer)
        {
            phone.CountTry();
            answer(response);
            if (phone.NeverStopsTalking)
            {
                await response.WriteAsync("No. And another thing: ", request.HttpContext.RequestAborted);
                await response.Body.FlushAsync(request.HttpContext.RequestAborted);
                await Task.Delay(Timeout.Infinite, request.HttpContext.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
            }

            return;
        }

        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body);
        var authorization = AuthenticationHeaderValue.Parse(request.Headers.Authorization.ToString());
        if (request.Headers.ContentEncoding != "aes128gcm" || request.Headers["TTL"].Count == 0 || request.Headers["Topic"].ToString().Length > 32
            || authorization.Scheme != "vapid" || phone.ReadToken(authorization.Parameter!) is not { } token)
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        phone.CountTry();
        phone.Take(new(phone.Read(body.ToArray()), request.Headers["TTL"], request.Headers["Topic"], request.Headers["Urgency"], token, $"https://{request.Host}"));
        response.StatusCode = StatusCodes.Status201Created;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}

/// <summary>A browser that gets notifications, with keys of its own that only it knows.</summary>
internal sealed class PretendPhone : IDisposable
{
    private readonly ECDiffieHellman _key;
    private readonly byte[] _auth;
    private readonly ConcurrentQueue<Pushed> _got = new();
    private int _tries;

    public PretendPhone(string host) : this(ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256), RandomNumberGenerator.GetBytes(16), host)
    {
    }

    public PretendPhone(ECDiffieHellman key, byte[] auth, string host = "push.example.net") =>
        (_key, _auth, Host, Path) = (key, auth, host, $"/fcm/send/{Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24))}");

    public string Host { get; }

    public string Path { get; }

    public string Endpoint => $"https://{Host}{Path}";

    /// <summary>What Payzo's page gave the browser when it switched notifications on.</summary>
    public string? MadeFor { get; set; }

    /// <summary>What the service says instead of taking a notification.</summary>
    public Action<HttpResponse>? Answers { get; set; }

    /// <summary>Whether the service begins to explain why, and never comes to an end.</summary>
    public bool NeverStopsTalking { get; set; }

    /// <summary>What the service waits for before it takes a notification.</summary>
    public Func<Task>? Waits { get; set; }

    /// <summary>What this phone has got.</summary>
    public Pushed[] Got => [.. _got];

    /// <summary>How often Payzo tried to send it something.</summary>
    public int Tries => _tries;

    /// <summary>What the browser's <c>PushSubscription.toJSON()</c> gives.</summary>
    public object Subscription => new { endpoint = Endpoint, expirationTime = (double?)null, keys = new { p256dh = Base64Url.EncodeToString(PublicKey), auth = Base64Url.EncodeToString(_auth) } };

    private byte[] PublicKey => PointOf(_key.ExportParameters(includePrivateParameters: false).Q);

    public void Take(Pushed pushed) => _got.Enqueue(pushed);

    public void CountTry() => Interlocked.Increment(ref _tries);

    /// <summary>Reads a notification, step by step as RFC 8291 (3.4) and RFC 8188 (2) say.</summary>
    public string Read(byte[] body)
    {
        var (salt, senderKey, locked) = (body[..16], body[21..(21 + body[20])], body[(21 + body[20])..]);
        using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = senderKey[1..33], Y = senderKey[33..] } });
        var shared = HKDF.DeriveKey(
            HashAlgorithmName.SHA256, _key.DeriveRawSecretAgreement(sender.PublicKey), 32, _auth, [.. "WebPush: info\0"u8, .. PublicKey, .. senderKey]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 16, salt, [.. "Content-Encoding: aes128gcm\0"u8]);
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 12, salt, [.. "Content-Encoding: nonce\0"u8]);
        var text = new byte[locked.Length - 16];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, locked.AsSpan(..^16), locked.AsSpan(^16..), text);
        var end = text.AsSpan().LastIndexOfAnyExcept((byte)0);
        Assert.Equal(2, text[end]); // the sign for the last piece, before the padding
        return System.Text.Encoding.UTF8.GetString(text.AsSpan(..end));
    }

    /// <summary>Checks that the token comes from whoever the browser has allowed.</summary>
    /// <returns>What is in it, or null.</returns>
    public JsonElement? ReadToken(string parameter)
    {
        var parts = parameter.Split(',').Select(part => part.Trim().Split('=', 2)).ToDictionary(part => part[0], part => part[1]);
        var key = Base64Url.DecodeFromChars(parts["k"]);
        var token = parts["t"].Split('.');
        using var signer = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = key[1..33], Y = key[33..] } });
        return parts["k"] == MadeFor
            && signer.VerifyData(System.Text.Encoding.ASCII.GetBytes($"{token[0]}.{token[1]}"), Base64Url.DecodeFromChars(token[2]), HashAlgorithmName.SHA256)
            ? JsonElement.Parse(Base64Url.DecodeFromChars(token[1])) : null;
    }

    public static byte[] PointOf(ECPoint point) => [4, .. point.X!, .. point.Y!];

    public void Dispose() => _key.Dispose();
}
