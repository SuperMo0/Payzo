using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BankGateway.CoreSystem;
using BankMessages;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Banks.Keeping;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What Payzo and a bank say to each other about a payment stays as proof of who said what. The server can add to it and can't read
/// it (docs/adr/0010-kept-messages.md). Here the messages are opened as their owner would do it: with the script and the private key,
/// which the server never has.
/// </summary>
public sealed class KeptMessageTests(PayzoServer server)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>What a new account has.</summary>
    private const long AllMoney = 25_000_000;

    private const string Order = "pain.001.001.09";
    private const string OrderAnswer = "pain.002.001.10";
    private const string Question = "payment-question";
    private const string QuestionAnswer = "payment-answer";

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_message_about_a_payment_is_kept_as_it_came_and_opens_with_the_key_that_no_server_has()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        // The payer's bank knows only that the money has left. So Payzo asks the other one too, which says that it is there.
        await stage.TellBankAsync(payer, new(SaysArrived: false));

        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));

        var kept = await KeptAsync(stage, payment);
        var opened = await Task.WhenAll(kept.Select(row => OpenAsync(row)));
        Assert.All(opened, one => Assert.Equal((0, "fits"), (one.ExitCode, one["Signature"])));
        Assert.Equal([Order, OrderAnswer, QuestionAnswer, QuestionAnswer, Question, Question], opened.Select(one => one["Kind"]).Order(StringComparer.Ordinal));
        // Exactly what went over the wire, in both directions, and nothing else.
        Assert.Equal(stage.Messenger.AllSigned.Order(StringComparer.Ordinal), opened.Select(one => one.Signed).Order(StringComparer.Ordinal));

        var order = Assert.Single(opened, one => one["Kind"] == Order);
        Assert.Equal(("payzo", $"{payment}", "no", "nothing"), (order["From"], order["Payment"], order["Reported"], order["Answers"]));
        Assert.All([payer.AccountNumber, recipient.AccountNumber, "750.00", $"{payment:N}"], part => Assert.Contains(part, order.Text, StringComparison.Ordinal));
        var answer = Assert.Single(opened, one => one["Kind"] == OrderAnswer);
        Assert.Equal((server.Bank.Address.AbsoluteUri, order["Number"]), (answer["From"], answer["Answers"]));
        Assert.Contains("<TxSts>ACSC</TxSts>", answer.Text, StringComparison.Ordinal);

        // The public key that checked each stands beside it, and never a private one.
        Assert.All(kept, row => Assert.Equal(["alg", "crv", "kid", "kty", "use", "x", "y"], row.GetProperty("checked_with").EnumerateObject().Select(part => part.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(2, kept.Select(row => row.GetProperty("checked_with").GetProperty("kid").GetString()).Distinct().Count());

        // The numbers in ADR 0010 about the size of a year come from here.
        var size = int.Parse(await stage.AskAsync($"select sum(pg_column_size(m.*)) from banks.kept_messages m where payment_id = '{payment}'"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(size, 21_000, 26_000);
    }

    /// <summary>The usual way: the first server takes care of the payment by itself, and nobody stands in between.</summary>
    [Fact]
    public async Task Whoever_steals_the_database_reads_nothing_in_the_kept_messages()
    {
        var (payer, recipient) = (await server.NewPersonAsync("jasmine"), await server.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 1_234_567);
        await payer.UntilAsync(payment, "completed");

        var rows = JsonElement.Parse(await server.AskAsync($"select jsonb_agg(to_jsonb(m)) from banks.kept_messages m where payment_id = '{payment}'")).EnumerateArray().ToList();

        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            // Base64 hides a text from the eye, and from nobody else.
            var parts = row.GetProperty("message").GetString()!.Split('.');
            var seen = string.Join('\n', [row.GetRawText(), .. parts.Select(part => Encoding.Latin1.GetString(Base64Url.DecodeFromChars(part)))]);
            Assert.All(
                [payer.AccountNumber, recipient.AccountNumber, payer.Name, recipient.Name, "12345.67", "1234567", "Document", "endToEndId"],
                secret => Assert.DoesNotContain(secret, seen, StringComparison.Ordinal));
            var header = JsonElement.Parse(Base64Url.DecodeFromChars(parts[0]));
            Assert.Equal((5, "RSA-OAEP", "A256CBC-HS512"), (parts.Length, header.GetProperty("alg").GetString(), header.GetProperty("enc").GetString()));
        }

        Assert.Equal(rows.Count, rows.Select(row => row.GetProperty("fingerprint").GetString()).Distinct().Count());
    }

    /// <summary>
    /// Also whoever takes over the running server, or finds a hole in it, gets no further than this. What the owner of the tables does
    /// is refused too, so that nobody deletes a proof by accident.
    /// </summary>
    [Fact]
    public async Task The_server_adds_messages_and_can_neither_read_nor_change_them()
    {
        await using var app = new NpgsqlConnection(server.AppDatabase);
        await app.OpenAsync(Cancelled);
        await using var owner = new NpgsqlConnection(server.ConnectionOfOwner("payzo"));
        await owner.OpenAsync(Cancelled);

        Assert.Equal("fingerprint number sender", await ColumnsAsync("SELECT"));
        Assert.Equal("", await ColumnsAsync("UPDATE"));
        foreach (var refused in (string[])
            [
                "select message from banks.kept_messages", "select * from banks.kept_messages", "select payment_id from banks.kept_messages",
                "update banks.kept_messages set message = ''", "update banks.kept_messages set report = null", "delete from banks.kept_messages", "truncate banks.kept_messages",
            ])
        {
            Assert.Equal((refused, PostgresErrorCodes.InsufficientPrivilege), (refused, await ErrorOfAsync(app, refused)));
            if (!refused.StartsWith("select", StringComparison.Ordinal))
            {
                Assert.Equal((refused, PostgresErrorCodes.RestrictViolation), (refused, await ErrorOfAsync(owner, refused)));
            }
        }

        Assert.Null(await ErrorOfAsync(app, "select sender, number, fingerprint from banks.kept_messages limit 1"));

        Task<string> ColumnsAsync(string right) => server.AskAsync(
            $"""
            select string_agg(attname, ' ' order by attname) from pg_attribute
            where attrelid = 'banks.kept_messages'::regclass and attnum > 0 and not attisdropped and has_column_privilege('payzo_app', attrelid, attnum, '{right}')
            """);

        static async Task<string?> ErrorOfAsync(NpgsqlConnection connection, string sql)
        {
            try
            {
                await using var command = new NpgsqlCommand(sql, connection);
                await command.ExecuteNonQueryAsync(Cancelled);
                return null;
            }
            catch (PostgresException error)
            {
                return error.SqlState;
            }
        }
    }

    /// <summary>A balance is shown and forgotten. So neither the question nor the answer stays anywhere.</summary>
    [Fact]
    public async Task Nothing_is_kept_of_a_balance_or_of_a_link()
    {
        const string name = "payzo_only_balances";
        await using var copy = server.Start(settings: await server.NewDatabaseAsync(name));
        var person = await server.NewPersonAsync(copy: copy.Http);

        Assert.Equal(AllMoney, (await person.Browser.GetAsync($"/linked-accounts/{person.Account}/balance")).Body.GetProperty("amount").GetInt64());

        Assert.Equal("0", await server.AskAsync("select count(*) from banks.kept_messages", name));
    }

    /// <summary>Money never moves without a trace of the order.</summary>
    [Fact]
    public async Task An_order_that_cannot_be_kept_is_not_sent_and_goes_out_as_soon_as_it_can()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_order_not_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, Order);

        await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment));

        Assert.Equal("sending", await payer.StateAsync(payment));
        Assert.Empty(stage.Messenger.AllSigned);
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));

        await MendAsync(stage);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Single(stage.Messenger.AllOrders);
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>The bank never got it, and says so. The person reads that no money left their account.</summary>
    [Fact]
    public async Task An_order_that_could_not_be_kept_in_time_ends_as_refused()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_order_never_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, Order);
        for (var minute = 0; minute < 5; minute++)
        {
            await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment, minute == 0 ? TimeSpan.Zero : Minute));
        }

        Assert.Equal("checking", await stage.TurnAsync(payment, Minute)); // from now on it is too late to send it, so Payzo only asks
        await MendAsync(stage);
        var seen = await stage.WaitAsync(payment, 20 * Minute);
        await payer.Browser.UnlockAsync();

        Assert.Equal("refused", seen[^1].State);
        Assert.InRange(seen[^1].At, 15 * Minute, 16 * Minute);
        Assert.Equal("bankNotReached", (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
    }

    /// <summary>The money has moved, and the bank says so. But there is no proof of what it said, so for Payzo it hasn't said it yet.</summary>
    [Fact]
    public async Task An_answer_that_cannot_be_kept_ends_nothing_until_it_can()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_answer_not_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, QuestionAnswer);

        await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment));
        Assert.Equal((AllMoney - 75_000, "sending"), (await stage.MoneyAsync(payer), await payer.StateAsync(payment)));
        await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment, Minute));
        await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment, 15 * Minute));
        await payer.Browser.UnlockAsync();
        Assert.Equal(("checking", "NoAnswer"), (await payer.StateAsync(payment), await stage.ReportsAsync(payment))); // people hear of it

        await MendAsync(stage);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Single(stage.Messenger.AllOrders);
        Assert.Equal("sending checking completed", await stage.StepsAsync(payment));
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer));
    }

    /// <summary>
    /// The bank has confirmed that it has the order, and that can't be kept. It ends nothing, so nothing has to wait for it. But if Payzo
    /// forgot it, a bank that loses its books could still say that it never had the payment, and the person would pay twice.
    /// </summary>
    [Fact]
    public async Task That_the_bank_has_an_order_is_remembered_also_if_its_answer_cannot_be_kept()
    {
        await using var stage = Stage.Build(server, core: right => new Undecided(right), database: await server.NewDatabaseAsync("payzo_confirmation_not_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Questions = Messenger.Lost;
        await BreakAsync(stage, OrderAnswer);

        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Contains(stage.Log.All, line => line.Contains($"{payment}", StringComparison.Ordinal) && line.Contains("couldn't be kept", StringComparison.Ordinal));

        await server.AskAsync($"delete from gateway.payment_orders where reference = '{payment:N}'", "test_bank_gateway");
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Lost, Messenger.Through);
        Assert.Equal("checking", (await stage.WaitAsync(payment, 30 * Minute))[^1].State);
        Assert.Single(stage.Messenger.AllOrders);
    }

    /// <summary>
    /// A database can also be slow. Nobody waits for longer than for a bank, the order stays here, and the payment isn't locked
    /// meanwhile: the person can look at it, and another copy of the server can take a step.
    /// </summary>
    [Fact]
    public async Task Whoever_waits_until_a_message_is_kept_holds_nobody_else_up()
    {
        const string name = "payzo_slow_to_keep";
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync(name), settings: ("Banks:Patience", "00:00:05"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, Order, how: "perform pg_sleep(60)");

        var turn = stage.TurnAsync(payment);
        var waiting = $"select count(*) from pg_stat_activity where datname = '{name}' and wait_event = 'PgSleep'";
        while (await stage.AskAsync(waiting) == "0")
        {
            Assert.False(turn.IsCompleted, "It kept the order at once.");
            await Task.Delay(20, Cancelled);
        }

        // This would be an error if anybody had locked the row.
        Assert.Equal($"{payment}", await stage.AskAsync($"select id from payments.payments where id = '{payment}' for update nowait"));
        Assert.Equal("sending", await payer.StateAsync(payment));
        Assert.Equal("1", await stage.AskAsync(waiting));

        Assert.Equal("sending", await turn.WaitAsync(TimeSpan.FromSeconds(20), Cancelled));
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
        await MendAsync(stage);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
    }

    /// <summary>Whoever looks into such a payment later (#48) finds the one message that is wrong among all others.</summary>
    [Theory]
    [InlineData("750.00", "751.00", "DoesNotFit", "AnswerDoesNotFit")]
    [InlineData("<TxSts>", "<Nonsense>", "Unreadable", "")]
    public async Task An_answer_that_does_not_count_is_kept_too_with_what_is_wrong_about_it(string right, string wrong, string report, string reported)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Changes = text => text.Replace(right, wrong, StringComparison.Ordinal);

        Assert.Equal("sending", await stage.TurnAsync(payment));

        Assert.Equal(reported, await stage.ReportsAsync(payment));
        var opened = await Task.WhenAll((await KeptAsync(stage, payment)).Select(row => OpenAsync(row)));
        Assert.Equal([(QuestionAnswer, report)], opened.Where(one => one["Reported"] != "no").Select(one => (one["Kind"], one["Reported"])));
        Assert.Contains(wrong, Assert.Single(opened, one => one["Reported"] == report).Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A number stands for one message for good. If a bank gives it to a second one, that can't be kept beside the first, so it counts
    /// for nothing.
    /// </summary>
    [Fact]
    public async Task An_answer_with_the_number_of_an_earlier_one_ends_nothing()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        await stage.TellBankAsync(payer, new(WaitsSeconds: 30));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("sending", await stage.TurnAsync(payment));
        stage.Messenger.AnswerNumber = $"{Guid.NewGuid()}";
        Assert.Equal("checking", await stage.TurnAsync(payment, TimeSpan.FromSeconds(11)));

        Assert.Equal("checking", await stage.TurnAsync(payment, Minute));
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer)); // the bank has said so, under the old number
        Assert.Equal("1", await stage.AskAsync($"select count(*) from banks.kept_messages where number = '{stage.Messenger.AnswerNumber}'"));

        stage.Messenger.AnswerNumber = null;
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
    }

    /// <summary>
    /// A bank that isn't sure whether we got its message sends it again, with the same number and a new signature. Two copies of the
    /// server can then have it at the same moment. It is there once, and a message that says something else under its number is another
    /// matter. No bank does that in an answer, so this test asks the part of the server that keeps them.
    /// </summary>
    [Fact]
    public async Task The_same_message_twice_at_the_same_moment_is_kept_once_and_another_one_with_its_number_never()
    {
        await using var second = server.Start();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var number = $"{Guid.NewGuid()}";
        var envelope = new Envelope("camt.054.001.08", number, "https://a-bank.example/", "payzo");

        var again = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => KeepAsync(i % 2 == 0 ? server.Services : second.Services, envelope, "It came back.", signed: $"Signature {i}")));

        Assert.All(again, Assert.True);
        Assert.Equal("1", await CountAsync());
        Assert.False(await KeepAsync(second.Services, envelope, "It never came back.", "Signature"));
        Assert.False(await KeepAsync(second.Services, envelope with { Kind = "pain.002.001.10" }, "It came back.", "Signature"));
        Assert.False(await KeepAsync(second.Services, envelope with { AnswerTo = "a question" }, "It came back.", "Signature"));
        Assert.Equal("1", await CountAsync());
        Assert.True(await KeepAsync(second.Services, envelope with { Sender = "https://another-bank.example/" }, "It never came back.", "Signature")); // it counts its own
        Assert.Equal("2", await CountAsync());

        Task<string> CountAsync() => server.AskAsync($"select count(*) from banks.kept_messages where number = '{number}'");

        async Task<bool> KeepAsync(IServiceProvider services, Envelope on, string text, string signed)
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<KeptMessages>().KeepAsync(new("test-banks", on, text, signed, MessageKeys.Of(key), PaymentId: null), Cancelled);
        }
    }

    /// <summary>The script is worth something only if it also notices what doesn't fit.</summary>
    [Fact]
    public async Task Whoever_opens_a_message_sees_if_somebody_has_changed_something_about_it()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        var kept = await KeptAsync(stage, payment);
        var (order, answer) = (kept.Single(row => row.GetProperty("kind").GetString() == Order), kept.Single(row => row.GetProperty("kind").GetString() == OrderAnswer));
        Assert.Equal(0, (await OpenAsync(order)).ExitCode);

        var withAnotherKey = await OpenAsync(order, KeysTests.NewArchive().PrivateKey);
        Assert.Contains("It is locked for the key", withAnotherKey.Errors, StringComparison.Ordinal);

        var parts = order.GetProperty("message").GetString()!.Split('.');
        parts[3] = (parts[3][0] == 'A' ? "B" : "A") + parts[3][1..];
        var changed = await OpenAsync(With(order, "message", string.Join('.', parts)));
        Assert.Contains("Somebody has changed it", changed.Errors, StringComparison.Ordinal);

        // Somebody with the database puts a message of their own there, or one under the name of another.
        var signedByAnother = await OpenAsync(With(order, "checked_with", answer.GetProperty("checked_with")));
        Assert.Contains("DOES NOT FIT", signedByAnother["Signature"], StringComparison.Ordinal);
        var anotherMessage = await OpenAsync(With(order, "number", answer.GetProperty("number")));
        Assert.Contains("IS NOT THE MESSAGE", anotherMessage["Signature"], StringComparison.Ordinal);
        Assert.All([withAnotherKey, changed, signedByAnother, anotherMessage], one => Assert.Equal(1, one.ExitCode));

        static JsonElement With(JsonElement row, string name, object value)
        {
            var other = row.EnumerateObject().ToDictionary(part => part.Name, part => (object)part.Value);
            other[name] = value;
            return JsonSerializer.SerializeToElement(other);
        }
    }

    /// <summary>Not when everything goes well, and not when the messages can't be kept, which writes the most into the log.</summary>
    [Fact]
    public async Task No_log_and_no_trace_has_a_message_in_it()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_kept_quietly"), settings: ("Logging:LogLevel:Default", "Trace"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var traced = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => traced.Enqueue(string.Join(
                ' ', [activity.DisplayName, activity.StatusDescription, .. activity.TagObjects.Concat(activity.Events.SelectMany(one => one.Tags)).Select(tag => $"{tag.Key}={tag.Value}")])),
        };
        ActivitySource.AddActivityListener(listener);

        Assert.Equal("completed", await stage.TurnAsync(await payer.PayAsync(recipient, 75_000)));
        foreach (var (kind, amount) in ((string, long)[])[(Order, 100), (OrderAnswer, 200), (QuestionAnswer, 300)])
        {
            var payment = await payer.PayAsync(recipient, amount);
            await BreakAsync(stage, kind);
            await Record.ExceptionAsync(() => stage.TurnAsync(payment));
            await MendAsync(stage);
            Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        }

        // Both were listening.
        Assert.Contains(traced, one => one.Contains("insert into banks.kept_messages", StringComparison.Ordinal));
        Assert.Contains(stage.Log.All, line => line.Contains("insert into banks.kept_messages", StringComparison.Ordinal));
        string[] secrets = [payer.AccountNumber, recipient.AccountNumber, "Document xmlns", "endToEndId", "eyJ"]; // the last is how every signed or locked message begins
        Assert.All(secrets, secret => Assert.DoesNotContain(stage.Log.All.Concat(traced), line => line.Contains(secret, StringComparison.Ordinal)));
    }

    /// <summary>From here on the database refuses to keep messages of one kind, as if there were no room for them.</summary>
    /// <param name="how">What happens instead.</param>
    private static Task<string> BreakAsync(Stage stage, string kind, string how = "raise exception 'There is no room.'") => stage.AskAsync(
        $"""
        create function banks.break() returns trigger language plpgsql as $$ begin {how}; return new; end $$;
        create trigger break before insert on banks.kept_messages for each row when (new.kind = '{kind}') execute function banks.break();
        """);

    private static Task<string> MendAsync(Stage stage) => stage.AskAsync("drop trigger break on banks.kept_messages; drop function banks.break");

    /// <summary>The rows about a payment, as somebody with the rights for it takes them out of the database.</summary>
    private static async Task<IReadOnlyList<JsonElement>> KeptAsync(Stage stage, Guid payment) =>
        [.. JsonElement.Parse(await stage.AskAsync($"select coalesce(jsonb_agg(to_jsonb(m)), '[]') from banks.kept_messages m where payment_id = '{payment}'")).EnumerateArray()];

    /// <summary>Opens a row with <c>scripts/open-bank-message.mjs</c>. That is Node's own encryption, so no part of ours checks itself here.</summary>
    /// <param name="key">The private key. By itself, the one that fits.</param>
    private static async Task<Opened> OpenAsync(JsonElement row, string? key = null)
    {
        var folder = Directory.CreateTempSubdirectory("payzo-kept-");
        try
        {
            var (keyFile, rowFile) = (Path.Combine(folder.FullName, "key.pem"), Path.Combine(folder.FullName, "message.json"));
            await File.WriteAllTextAsync(keyFile, key ?? PayzoServer.BankArchive.PrivateKey, Cancelled);
            await File.WriteAllTextAsync(rowFile, row.GetRawText(), Cancelled);
            using var node = Process.Start(new ProcessStartInfo("node", [Path.Combine(AppContext.BaseDirectory, "open-bank-message.mjs"), keyFile, rowFile])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            })!;
            var (printed, errors) = (node.StandardOutput.ReadToEndAsync(Cancelled), node.StandardError.ReadToEndAsync(Cancelled));
            await node.WaitForExitAsync(Cancelled);
            return new(node.ExitCode, await printed, await errors);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>What the script prints: some lines with names, the text of the message, and the signed message as it came.</summary>
    private sealed record Opened(int ExitCode, string Printed, string Errors)
    {
        private readonly string[] _parts = Printed.Split("\n\n");

        public string Text => _parts[1];

        public string Signed => _parts[2].Split('\n')[1];

        public string this[string name] => _parts[0].Split('\n').Single(line => line.StartsWith($"{name}: ", StringComparison.Ordinal))[(name.Length + 1)..].Trim();
    }

    /// <summary>A core system that never gets to the order, so the bank can say only that it has it.</summary>
    private sealed class Undecided(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => Task.FromResult(new BookingAnswer(BookingOutcome.TooLate));
    }
}
