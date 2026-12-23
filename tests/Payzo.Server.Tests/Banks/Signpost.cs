using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// Stands where Payzo looks for the bank. It says where everything is, like the bank itself, and has nothing else. So a test can
/// let one part of the bank be silent, or send Payzo somewhere else for it.
/// </summary>
internal static class Signpost
{
    /// <param name="bank">Everything that isn't changed is there.</param>
    /// <param name="build">Adds places of its own.</param>
    /// <param name="change">Changes the description of the bank, which has these places. It gets the signpost's own address.</param>
    public static async Task<WebApplication> StartAsync(TestBankServer bank, Action<WebApplication>? build = null, Action<JsonObject, string>? change = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listener => listener.UseHttps(TestBankServer.Certificate)));
        var signpost = builder.Build();
        signpost.MapGet("/.well-known/openid-configuration", async () =>
        {
            using var client = bank.NewClient();
            var description = (await client.GetFromJsonAsync<JsonObject>(".well-known/openid-configuration"))!;
            change?.Invoke(description, signpost.Address);
            return description;
        });
        build?.Invoke(signpost);
        await signpost.StartAsync(TestContext.Current.CancellationToken);
        return signpost;
    }

    extension(WebApplication signpost)
    {
        public string Address => $"{signpost.Urls.Single().Replace("127.0.0.1", "localhost", StringComparison.Ordinal)}/";

        /// <summary>For the server that should look for the bank here.</summary>
        public (string Name, string Value) Setting => ("Banks:Gateways:0:ServerAddress", signpost.Address);
    }
}
