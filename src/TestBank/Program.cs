using BankGateway;
using TestBank.Controls;
using TestBank.Core;
using TestBank.SignIn;

namespace TestBank;

/// <summary>
/// Two invented banks with test money. The program is what a real bank's would be: the gateway, an adapter to the core
/// system and a way to sign in. Here the last two are pretend.
/// </summary>
public sealed class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        // The largest request is a small form.
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);
        builder.Services.AddOptions<TestBankSettings>().BindConfiguration(TestBankSettings.Section).ValidateDataAnnotations().ValidateOnStart();
        // ASP.NET Core logs the full address of every request, and one of a link has the reference to it.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        builder.AddBankGateway(TestSignIn.Person);
        builder.AddPretendCoreSystem();
        builder.AddTestControls();
        builder.AddTestSignIn();

        var app = builder.Build();
        if (args is ["migrate"])
        {
            await app.Services.MigrateBankGatewayAsync();
            await app.Services.MigratePretendCoreSystemAsync();
            return;
        }

        app.UseBankGateway();
        app.MapGet("/accounts", () => "here");
        await app.RunAsync();
    }
}
