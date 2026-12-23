namespace Payzo.Server.Database;

internal static class ScopeForCustomer
{
    /// <summary>
    /// For the few things that the server has to know or do for somebody else than the one who asks, such as finding the
    /// account where a recipient gets money. Everything in this scope is for that customer, and its transactions see their
    /// rows and nobody else's. So no policy has to let one customer see another's rows (docs/adr/0001-row-level-security.md).
    /// What comes out of it must never go to the one who asked, unless they may know it.
    /// </summary>
    public static AsyncServiceScope CreateScopeFor(this IServiceScopeFactory scopes, Guid customer)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(customer);
        return scope;
    }
}
