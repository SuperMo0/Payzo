using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BankGateway;
using BankGateway.CoreSystem;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using TestBank.Core;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The real test bank with its own databases, listening with HTTPS on a free port. Here it checks certificates itself, and
/// not the program in front of it as in compose.yaml. People and servers come to the same address.
/// </summary>
public sealed class TestBankServer : WebApplicationFactory<TestBank.Program>
{
    /// <summary>Where the app's page is to which people come back. Nobody opens it here.</summary>
    public const string ReturnTo = "https://payzo.example/bank-link";

    /// <summary>For a Payzo that reaches one of the banks here through a connection of its own. People come back to another page then.</summary>
    public const string AnotherConnection = "another-connection";

    private readonly Func<string, string, string> _database;
    private readonly Uri _keysOfPayzo;
    private readonly TimeProvider? _clock;
    private readonly string _environment;
    private readonly Action<IServiceCollection>? _services;
    private readonly (string Name, string Value)[] _settings;

    private TestBankServer(
        Func<string, string, string> database, Uri keysOfPayzo, TimeProvider? clock, (string Name, string Value)[] settings,
        string environment = "Development", Action<IServiceCollection>? services = null)
    {
        (_database, _keysOfPayzo, _clock, _settings, _environment, _services) = (database, keysOfPayzo, clock, settings, environment, services);
        Address = new Uri($"https://localhost:{FreePort()}/");
        UseKestrel(options => options.ListenLocalhost(Address.Port, listener => listener.UseHttps(https =>
        {
            https.ServerCertificate = Certificate;
            https.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
            https.AllowAnyClientCertificate(); // the gateway decides
            // Here people without a certificate and Payzo's server are one process. .NET would let one go on with the
            // TLS session of the other, and then Payzo's certificate doesn't arrive.
            https.OnAuthenticate = (_, connection) => connection.AllowTlsResume = false;
        })));
    }

    public Uri Address { get; }

    /// <summary>
    /// What the bank shows whoever connects. It is made anew for each run, because outside a developer's own computer Payzo
    /// refuses the public one from the repository.
    /// </summary>
    internal static X509Certificate2 Certificate { get; } = NewCertificate();

    /// <summary>What Payzo's server has to know to find this bank. The names of the banks are those of a developer's computer.</summary>
    internal (string Name, string Value)[] Settings =>
    [
        .. from setting in PayzoForDevelopment.GetSection("Banks:Gateways:0").AsEnumerable()
           where setting.Value is not null
           select (setting.Key, setting.Value),
        ("Banks:ReturnAddresses:0", ReturnTo),
        ("Banks:Gateways:0:Issuer", Address.AbsoluteUri),
        ("Banks:Gateways:0:ServerAddress", Address.AbsoluteUri),
        ("Banks:Gateways:0:Certificate", Certificate.ExportCertificatePem()),
    ];

    private static readonly IConfiguration PayzoForDevelopment =
        new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json")).Build();

    /// <summary>
    /// For <see cref="Another"/>, when it takes the place of this one: partners know the bank by its name, and what one
    /// copy has given out counts only for the same.
    /// </summary>
    internal (string Name, string Value) ItsName => ("Gateway:PublicAddress", Address.AbsoluteUri);

    /// <summary>Another copy with the same databases, and its own settings, clock or parts.</summary>
    internal TestBankServer Another(
        TimeProvider? clock = null, Action<IServiceCollection>? services = null, params (string Name, string Value)[] settings)
    {
        var copy = new TestBankServer(_database, _keysOfPayzo, clock, settings, services: services);
        copy.StartServer();
        return copy;
    }

    /// <summary>Tries to start it outside a developer's computer, with these settings and no others. Answers what it says.</summary>
    internal string RefusesToStartInProduction(params (string Name, string Value)[] settings) => RefusesToStartIn("Production", settings);

    /// <param name="environment">What somebody has written into <c>ASPNETCORE_ENVIRONMENT</c>.</param>
    internal string RefusesToStartIn(string environment, params (string Name, string Value)[] settings)
    {
        using var copy = new TestBankServer(_database, _keysOfPayzo, clock: null, settings, environment);
        return Assert.ThrowsAny<Exception>(copy.StartServer).ToString();
    }

    internal static async Task<TestBankServer> StartAsync(Func<string, string, string> database, Uri keysOfPayzo)
    {
        var bank = new TestBankServer(database, keysOfPayzo, clock: null, []);
        await bank.PrepareAsync();
        return bank;
    }

    /// <summary>What the bank's <c>migrate</c> command does.</summary>
    internal async Task PrepareAsync()
    {
        await Services.MigrateBankGatewayAsync();
        await Services.MigratePretendCoreSystemAsync();
    }

    /// <summary>
    /// Does once what the bank does by itself every second or minute, such as <c>TellPartners</c>. A copy with a clock of its own does none of it
    /// unless a test wants it to.
    /// </summary>
    internal async Task RunAsync(string job, CancellationToken? cancellationToken = null)
    {
        var type = typeof(GatewayExtensions).Assembly.GetTypes().Single(type => type.Name == job && type.IsAssignableTo(typeof(IJob)));
        await using var scope = Services.CreateAsyncScope();
        await ((IJob)ActivatorUtilities.CreateInstance(scope.ServiceProvider, type)).Execute(null!, cancellationToken ?? TestContext.Current.CancellationToken);
    }

    /// <summary>What a bank's adapter gives to the gateway.</summary>
    internal async Task<T> AskCoreAsync<T>(Func<ICoreSystem, Task<T>> question, string bank = "jasmine")
    {
        await using var scope = Services.CreateAsyncScope();
        return await question(scope.ServiceProvider.GetRequiredKeyedService<ICoreSystem>(bank));
    }

    /// <summary>What the bank's own page does.</summary>
    internal async Task<T> AtTheCounterAsync<T>(Func<TestAccounts, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TestAccounts>());
    }

    /// <summary>An HTTP client that trusts this bank's address, with or without a certificate of its own.</summary>
    internal HttpClient NewClient(X509Certificate2? certificate = null)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            CookieContainer = new CookieContainer(),
            ServerCertificateCustomValidationCallback = (_, shown, _, _) => shown?.Thumbprint == Certificate.Thumbprint,
        };
        if (certificate is not null)
        {
            handler.ClientCertificates.Add(certificate);
        }

        return new HttpClient(handler) { BaseAddress = Address };
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        (string Name, string Value)[] settings =
        [
            ("Gateway:Database", _database("test_bank_gateway", "test_bank_gateway")),
            ("Gateway:PublicAddress", Address.AbsoluteUri),
            ("Gateway:ServerAddress", Address.AbsoluteUri),
            ("Gateway:Partners:0:ReturnAddresses:0", $"{ReturnTo}/test-banks"),
            // For all tests together. Some copies save the partner anew in the database that all share, and one with a shorter list would take
            // an address away from a test that runs beside it.
            ("Gateway:Partners:0:ReturnAddresses:1", $"{ReturnTo}/palm"),
            ("Gateway:Partners:0:ReturnAddresses:2", $"{ReturnTo}/{AnotherConnection}"),
            ("Gateway:Partners:0:KeysAddress", _keysOfPayzo.AbsoluteUri),
            ("Gateway:Partners:0:Certificates:0", X509Certificate2.CreateFromPem(PayzoServer.BankConnection).ExportCertificatePem()),
            ("TestBank:CoreDatabase", _database("test_bank_core", "test_bank_core")),
            ("TestBank:CoreDatabaseForGateway", _database("test_bank_gateway", "test_bank_core")),
            ("Logging:LogLevel:Default", "Warning"),
            .. _settings,
        ];
        foreach (var (name, value) in settings)
        {
            builder.UseSetting(name, value);
        }

        if (_services is not null)
        {
            builder.ConfigureTestServices(_services);
        }

        if (_clock is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(_clock);
                // All copies share one database. The one with the clock ahead would clean up at once, by its own time, and
                // delete the codes and requests that the others have just given out.
                services.Remove(services.Single(service => service.ImplementationType == typeof(QuartzHostedService)));
            });
        }
    }

    private static X509Certificate2 NewCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=test bank", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false)); // a server's
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    /// <summary>
    /// The system gives the ports from 32768 on (from 49152 on Windows and macOS) to whoever asks for any. Another test could get the
    /// same one after this has found it free, and before a server listens there. So it is one from below, and each is given out once,
    /// because tests run at the same time.
    /// </summary>
    internal static int FreePort()
    {
        int port;
        do
        {
            port = 20_000 + (Interlocked.Increment(ref _lastPort) % 10_000);
        }
        while (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(one => one.Port == port));
        return port;
    }

    /// <summary>It begins anywhere, for several runs side by side.</summary>
    private static int _lastPort = RandomNumberGenerator.GetInt32(10_000);
}
