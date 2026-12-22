using System.ComponentModel.DataAnnotations;

namespace Payzo.Server;

/// <summary>Where the server's data lives. Checked at start-up, so a missing setting stops the server.</summary>
internal sealed class ConnectionStrings
{
    /// <summary>The PostgreSQL database.</summary>
    [Required]
    public string Payzo { get; init; } = "";

    /// <summary>Redis: data that expires, such as codes and rate limits.</summary>
    [Required]
    public string Redis { get; init; } = "";
}
