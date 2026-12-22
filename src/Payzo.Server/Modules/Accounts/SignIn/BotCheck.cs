using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.Json;
using Altcha;
using Microsoft.Extensions.Options;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>How much work a phone does before it gets a code.</summary>
internal sealed class BotCheckOptions
{
    public const string Section = "SignIn:BotCheck";

    /// <summary>
    /// How many sums a phone has to try, on average. Twice as many take twice as long. docs/adr/0008-codes-and-abuse.md
    /// says how long this takes on a cheap phone.
    /// </summary>
    [Range(1, 100_000)]
    public int Tries { get; init; } = 250;

    /// <summary>How hard each of these sums is: rounds of PBKDF2 (RFC 8018).</summary>
    [Range(1, 1_000_000)]
    public int Rounds { get; init; } = 5_000;
}

/// <summary>
/// The sum, in the words of <see href="https://altcha.org/docs/v2/">ALTCHA</see>, whose library in the app solves it.
/// </summary>
/// <param name="Parameters">What to calculate. The signature covers it, so it comes back exactly as it is.</param>
/// <param name="Signature">Shows that the question is ours.</param>
internal sealed record BotCheckQuestion(JsonElement Parameters, string Signature);

/// <summary>
/// Makes robots pay for each code with computing time: the phone has to solve a sum, which nobody sees. It asks for
/// nothing about the person and calls nobody outside. It doesn't prove that somebody is human, so the limits and the
/// daily budget are still what holds.
/// </summary>
internal sealed class BotCheck(IOptions<BotCheckOptions> options, KeyedHash hash, IConnectionMultiplexer redis, TimeProvider time)
{
    /// <summary>Enough to find one's Telegram and to correct the number.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>What the answers here are good for. Another place that asks for one needs a purpose of its own.</summary>
    private const string Purpose = "sign-in-code";

    private readonly string _secret = hash.Of("bot-check", "question");
    private readonly string _keySecret = hash.Of("bot-check", "answer");

    public BotCheckQuestion Ask()
    {
        var tries = options.Value.Tries;
        var question = AltchaPow.CreateChallenge(new()
        {
            Algorithm = "PBKDF2/SHA-256",
            Cost = options.Value.Rounds,
            // Always between half and one and a half times as many, so nobody is unlucky for long.
            Counter = RandomNumberGenerator.GetInt32(tries / 2, tries + (tries / 2) + 1),
            // The library's own time limit looks at the computer's clock and not at our TimeProvider.
            Data = new Dictionary<string, object?> { ["for"] = Purpose, ["until"] = (time.GetUtcNow() + Lifetime).ToUnixTimeSeconds() },
            HmacSignatureSecret = _secret,
            HmacKeySignatureSecret = _keySecret,
        });
        return new(JsonSerializer.SerializeToElement(question.Parameters, AltchaJson.SerializerOptions), question.Signature!);
    }

    /// <summary>
    /// Whether this is the solution of a question of ours, for this purpose, in time, and used for the first time on any
    /// copy of the server.
    /// </summary>
    public async Task<bool> PassesAsync(string solution)
    {
        if (Read(solution) is not { Challenge.Parameters: { } question } answer || !IsRight(answer)
            // From here on, all of this is what we signed.
            || question.Data is not { } data || data["for"].GetString() != Purpose)
        {
            return false;
        }

        var left = DateTimeOffset.FromUnixTimeSeconds(data["until"].GetInt64()) - time.GetUtcNow();
        return left > TimeSpan.Zero
            && await redis.GetDatabase().StringSetAsync($"bot-check:{question.Nonce}", "used", Lifetime, When.NotExists);
    }

    private bool IsRight(Payload answer)
    {
        try
        {
            return AltchaPow.VerifySolution(new()
            {
                Challenge = answer.Challenge,
                Solution = answer.Solution,
                HmacSignatureSecret = _secret,
                HmacKeySignatureSecret = _keySecret,
            }).Verified;
        }
        catch (AltchaException)
        {
            return false;
        }
    }

    private static Payload? Read(string solution)
    {
        try
        {
            return JsonSerializer.Deserialize<Payload>(Convert.FromBase64String(solution), AltchaJson.SerializerOptions);
        }
        catch (Exception error) when (error is FormatException or JsonException)
        {
            return null;
        }
    }
}

internal static class GetBotCheck
{
    public static void MapGetBotCheck(this IEndpointRouteBuilder api) =>
        api.MapGet("/sign-in/bot-check", (BotCheck botCheck) => TypedResults.Ok(botCheck.Ask()))
            .WithName("getBotCheck")
            .WithTags("Accounts")
            .WithSummary("A sum that the app has to solve before it can ask for a code.");
}
