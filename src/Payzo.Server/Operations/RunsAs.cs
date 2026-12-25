namespace Payzo.Server.Operations;

/// <summary>
/// What this copy of the program is for. All are the same program with the same settings, except for this one and for the user
/// with which they sign in to the database.
/// </summary>
internal enum RunsAs
{
    /// <summary>Answers the app, and takes care of payments. Several run at once.</summary>
    Server,

    /// <summary>
    /// Publishes events and tells people what happened, so that a slow provider or a Kafka that is down holds up nobody who
    /// pays. It has no endpoints for the app. One is enough, and two do no harm, as while a release goes out.
    /// </summary>
    Worker,
}

internal static class RunsAsExtensions
{
    /// <summary>From the setting <c>RunsAs</c>. The program doesn't start with a name that it doesn't know.</summary>
    public static bool IsWorker(this IHostApplicationBuilder builder) => builder.Configuration.IsWorker();

    public static bool IsWorker(this IConfiguration configuration) => configuration.GetValue<RunsAs>(nameof(RunsAs)) == RunsAs.Worker;
}
