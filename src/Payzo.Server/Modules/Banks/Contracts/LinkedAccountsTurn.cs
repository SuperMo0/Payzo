using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>Holds nothing yet, so that its test can fail first.</summary>
internal static class LinkedAccountsTurn
{
    public static Task<bool> HoldLinkedAccountAsync(this DatabaseFacade transaction, Guid account, CancellationToken cancellationToken) => Task.FromResult(true);
}
