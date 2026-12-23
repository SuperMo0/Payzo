using System.Text.Json;

namespace Payzo.Server.Tests.Payments;

/// <summary>What the tests about kept messages of banks share: the kinds there are, a database that doesn't keep one, and a look at the rows.</summary>
internal static class Keeping
{
    public const string Order = "pain.001.001.09";
    public const string OrderAnswer = "pain.002.001.10";
    public const string Question = "payment-question";
    public const string QuestionAnswer = "payment-answer";

    /// <summary>What a new account has.</summary>
    public const long AllMoney = 25_000_000;

    /// <summary>For <see cref="BreakAsync"/>: it keeps nobody's message, and doesn't say so either.</summary>
    public const string TakesForever = "perform pg_sleep(60)";

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>From here on the database refuses to keep messages of one kind, as if there were no room for them.</summary>
    /// <param name="how">What happens instead.</param>
    /// <param name="connection">Only those of this one, if the banks have several.</param>
    public static Task<string> BreakAsync(Stage stage, string kind, string how = "raise exception 'There is no room.'", string? connection = null) => stage.AskAsync(
        $"""
        create function banks.break() returns trigger language plpgsql as $$ begin {how}; return new; end $$;
        create trigger break before insert on banks.kept_messages for each row
          when (new.kind = '{kind}' and new.connection = coalesce({(connection is null ? "null" : $"'{connection}'")}, new.connection)) execute function banks.break();
        """);

    public static Task<string> MendAsync(Stage stage) => stage.AskAsync("drop trigger break on banks.kept_messages; drop function banks.break");

    /// <summary>Waits until a database that <see cref="TakesForever"/> has been given a message.</summary>
    /// <param name="turn">Whoever has to give it one.</param>
    public static async Task UntilItKeepsAsync(Stage stage, Task turn)
    {
        while (await stage.AskAsync(SleepingNow) == "0")
        {
            Assert.False(turn.IsCompleted, "Nobody waits until a message is kept.");
            await Task.Delay(20, Cancelled);
        }
    }

    /// <summary>How many wait for that, in the database that is asked.</summary>
    public const string SleepingNow = "select count(*) from pg_stat_activity where datname = current_database() and wait_event = 'PgSleep'";

    /// <summary>The rows about a payment, as somebody with the rights for it takes them out of the database.</summary>
    public static async Task<IReadOnlyList<JsonElement>> KeptAsync(Stage stage, Guid payment) =>
        [.. JsonElement.Parse(await stage.AskAsync($"select coalesce(jsonb_agg(to_jsonb(m)), '[]') from banks.kept_messages m where payment_id = '{payment}'")).EnumerateArray()];

    /// <summary>What kind each message is, and why people have to look at it: nothing, if they don't have to.</summary>
    public static async Task<IEnumerable<(string Kind, string Report)>> KindsAsync(Stage stage, Guid payment) =>
        (await KeptAsync(stage, payment)).Select(row => (row.GetProperty("kind").GetString()!, row.GetProperty("report").GetString() ?? ""));

    /// <summary>The bank loses its books. From now on it says that it doesn't know the payment, and it never hears of it again.</summary>
    public static async Task ForgetAsync(PayzoServer server, Stage stage, Guid payment)
    {
        await server.AskAsync($"delete from gateway.payment_orders where reference = '{payment:N}'", "test_bank_gateway");
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Lost, Messenger.Through);
    }
}
