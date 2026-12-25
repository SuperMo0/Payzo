using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>How long people stay signed in. Checked at start-up.</summary>
internal sealed class SessionLifetimes
{
    public const string Section = "Sessions";

    /// <summary>A phone that didn't open the app for this long is signed out.</summary>
    [Range(typeof(TimeSpan), "00:10:00", "90.00:00:00")]
    public TimeSpan Unused { get; init; } = TimeSpan.FromDays(30);

    /// <summary>After this long, every phone has to sign in again.</summary>
    [Range(typeof(TimeSpan), "00:10:00", "365.00:00:00")]
    public TimeSpan Longest { get; init; } = TimeSpan.FromDays(90);

    /// <summary>A session is over if it was last used, or began, at these times or before.</summary>
    public (DateTimeOffset Unused, DateTimeOffset Longest) Oldest(DateTimeOffset now) => (now - Unused, now - Longest);
}
