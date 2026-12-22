using System.Text.Json;

namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>What the browser needs, as the W3C writes it down, with a challenge that works once.</summary>
public sealed record PasskeyOptionsResponse(JsonElement Options);
