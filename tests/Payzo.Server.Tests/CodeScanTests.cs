using System.Reflection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Payzo.Server.Tests;

/// <summary>
/// On every pull request, CodeQL follows what a person sends through the code, to find for example a
/// database question that it can change. It starts at the parameters of a lambda. As of CodeQL 2.27.7 it
/// doesn't see a method that is passed by its name, so it would check nothing behind such an endpoint
/// and not say so.
/// </summary>
public sealed class CodeScanTests(PayzoServer server)
{
    [Fact]
    public void Every_endpoint_is_a_lambda_so_that_CodeQL_checks_it()
    {
        var handlers = server.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .Select(endpoint => (Endpoint: endpoint.DisplayName, Handler: endpoint.Metadata.GetMetadata<MethodInfo>()?.Name))
            .Where(endpoint => endpoint.Handler is not null)
            .ToArray();

        Assert.NotEmpty(handlers);
        // The compiler puts a "<" in the names of lambdas.
        Assert.DoesNotContain(handlers, endpoint => !endpoint.Handler!.StartsWith('<'));
    }
}
