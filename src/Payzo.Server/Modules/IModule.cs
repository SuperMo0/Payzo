namespace Payzo.Server.Modules;

/// <summary>
/// The way into one module of the server. Everything another module may use sits in the module's
/// <c>Contracts</c> namespace; the rest is private to it, and <c>ModuleBoundaryTests</c> enforces that.
/// </summary>
internal interface IModule
{
    /// <summary>Registers what the module needs.</summary>
    void AddServices(IHostApplicationBuilder builder)
    {
    }

    /// <summary>Adds the module's endpoints under <c>/api/v1</c>.</summary>
    void MapEndpoints(IEndpointRouteBuilder api)
    {
    }
}
