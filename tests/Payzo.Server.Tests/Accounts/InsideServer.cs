using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts;
using Payzo.Server.Modules.Accounts.Sessions;

namespace Payzo.Server.Tests.Accounts;

/// <summary>For the parts of the server that no endpoint uses yet.</summary>
internal static class InsideServer
{
    /// <summary>Runs something inside the server, as a request of a signed-in phone would.</summary>
    /// <param name="copy">The copy of the server.</param>
    /// <param name="customer">Whose phone it is.</param>
    /// <param name="run">What the request does.</param>
    /// <param name="phone">Which of their phones: 0 is the one that signed in first.</param>
    public static async Task AsPhoneAsync(this PayzoServer.RunningServer copy, Guid customer, Func<IServiceProvider, HttpContext, Task> run, int phone = 0)
    {
        await using var scope = copy.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<CurrentCustomer>().Set(customer);
        var database = services.GetRequiredService<AccountsDbContext>();
        await using (await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            var sessions = await database.Sessions.AsNoTracking().OrderBy(session => session.SignedInAt).ToListAsync(TestContext.Current.CancellationToken);
            services.GetRequiredService<CurrentSession>().Set(sessions[phone], isLocked: false);
        }

        await run(services, new DefaultHttpContext { RequestServices = services });
    }
}
