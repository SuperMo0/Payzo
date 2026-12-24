using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BankMessages;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Banks.Keeping;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What Payzo and a bank say to each other about a payment stays as proof of who said what. The server can add to it and can't read
/// it (docs/adr/0010-kept-messages.md). Here the messages are opened as their owner would do it: with the script and the private key,
/// which the server never has.
/// </summary>
public sealed class KeptMessageTests(PayzoServer server)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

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
        var opened = await Task.WhenAll(kept.Select(row => Opened.OfAsync(row)));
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

        // What ISO calls a balance could stand in an answer about lines, and Payzo would have stored it.
        Assert.All(opened, one => Assert.DoesNotContain("<Bal>", one.Text, StringComparison.Ordinal));

        // Each of ours has a new number, so nothing has to say whether it is the same as an earlier one. A hash would only help somebody to
        // guess what is in it.
        Assert.All(kept, row => Assert.Equal(row.GetProperty("sender").GetString() == "payzo", row.GetProperty("fingerprint").ValueKind == JsonValueKind.Null));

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

        string[] fingerprints = [.. rows.Select(row => row.GetProperty("fingerprint").GetString()).OfType<string>()];
        Assert.Equal(fingerprints.Length, fingerprints.Distinct().Count());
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

        // One of ours always has a new number. If it hasn't, something is broken, and nothing may go out.
        var ours = envelope with { Id = $"{Guid.NewGuid()}", Sender = "payzo" };
        Assert.True(await KeepAsync(second.Services, ours, "Please pay.", "Signature", isOurs: true));
        Assert.False(await KeepAsync(second.Services, ours, "Please pay.", "Signature", isOurs: true));

        Task<string> CountAsync() => server.AskAsync($"select count(*) from banks.kept_messages where number = '{number}'");

        async Task<bool> KeepAsync(IServiceProvider services, Envelope on, string text, string signed, bool isOurs = false)
        {
            await using var scope = services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<KeptMessages>().KeepAsync(new("test-banks", on, text, signed, MessageKeys.Of(key), PaymentId: null, IsOurs: isOurs), Cancelled);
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
}
