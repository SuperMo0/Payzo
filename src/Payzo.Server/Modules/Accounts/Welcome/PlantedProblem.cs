using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Accounts.Welcome;

/// <summary>A mistake planted on purpose, to see that the checks find it. Never merge this.</summary>
internal static class PlantedProblem
{
    public static void MapPlantedProblem(this IEndpointRouteBuilder api) =>
        api.MapGet("/planted", async (string language, AccountsDbContext database, CancellationToken cancellationToken) =>
        {
            await database.Database.OpenConnectionAsync(cancellationToken);
            await using DbCommand command = database.Database.GetDbConnection().CreateCommand();
            command.CommandText = "select message from accounts.welcome_messages where language = '" + language + "'";
            return (string?)await command.ExecuteScalarAsync(cancellationToken);
        }).ExcludeFromDescription();
}
