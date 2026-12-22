namespace Payzo.Server.Modules.Accounts.Sessions;

internal static class NoteActivity
{
    /// <summary>
    /// The only request that counts as use. The app sends it when somebody taps or types, and never by itself. A locked
    /// phone can't open itself with it.
    /// </summary>
    public static void MapNoteActivity(this IEndpointRouteBuilder api) =>
        api.MapPost("/session/activity", async (
                AccountsDbContext database, SessionLock sessionLock, CurrentSession session, CancellationToken cancellationToken) =>
            {
                await sessionLock.NoteActivityAsync(database, session, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithMetadata(new WorksWhileLocked())
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("noteActivity")
            .WithTags("Accounts")
            .WithSummary("Says that somebody is using the app, so it stays open for another five minutes.");
}
