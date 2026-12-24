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

    /// <summary>Kafka, which only the worker talks to: one server or several, such as <c>kafka:9092</c>.</summary>
    public string Kafka { get; init; } = "";
}
