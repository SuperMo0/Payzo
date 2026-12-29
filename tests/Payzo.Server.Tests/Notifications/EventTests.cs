using System.Net;
using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Notifications;

/// <summary>The way of an event from the database through Kafka to a person, and everything that can stand still or get lost there.</summary>
public sealed class EventTests(PayzoServer server)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>
    /// A server doesn't even know where Kafka is. So nothing that happens there can hold up somebody who pays. And when it is back, people
    /// hear how things stand now, and not what was so an hour ago.
    /// </summary>
    [Fact]
    public async Task While_Kafka_is_down_people_pay_and_their_messages_come_late()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_without_kafka", isWorking: false);
        await stage.StartWorkerAsync(("ConnectionStrings:Kafka", "127.0.0.1:1"));
        var (payer, recipient, phone) = await stage.NewPairAsync();
        using var metrics = new EventMetrics(stage.Worker.Services);

        var first = await stage.PayAsync(payer, recipient, 100, steps: [PaymentState.Settled, PaymentState.Completed]);
        var second = await stage.PayAsync(payer, recipient, 200, steps: [PaymentState.Settled, PaymentState.Completed]);
        await WorkerStage.UntilAsync(() => Task.FromResult(stage.Log.All.Any(line => line.StartsWith("Kafka takes no events", StringComparison.Ordinal))), () => Task.FromResult("Nobody says that Kafka is down."));
        await WorkerStage.UntilAsync(() => Task.FromResult(metrics.Read("payzo.events.unpublished") == 6), () => Task.FromResult($"{metrics.Read("payzo.events.unpublished")} events are said to be waiting."));
        Assert.True(metrics.Read("payzo.events.oldest") > 0);
        Assert.Empty(phone.Got);

        await stage.StopWorkerAsync();
        await stage.StartWorkerAsync();
        foreach (var payment in (Guid[])[first, second])
        {
            await stage.IsHandledAsync(payment, PaymentState.Settled);
            await stage.IsHandledAsync(payment);
        }

        Assert.Equal(["\u20661\u2069", "\u20662\u2069"], phone.Got.Select(got => got.Title.Split(' ')[3]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Kafka can lose what it already took, because there is no second one with a copy. Then somebody lets it have everything of the last
    /// days again (docs/adr/0007-backups.md).
    /// </summary>
    [Fact]
    public async Task After_Kafka_lost_everything_all_events_can_be_sent_again_and_each_message_comes_once()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_lost_events");
        var (payer, recipient, phone) = await stage.NewPairAsync();
        var told = await stage.PayAsync(payer, recipient, 100);
        await stage.IsHandledAsync(told);
        await stage.StopWorkerAsync();

        // Two more, which nobody has heard of when they are lost. That Kafka had them, the database says.
        var lost = new[] { await stage.PayAsync(payer, recipient, 200), await stage.PayAsync(payer, recipient, 300) };
        await stage.AskAsync("""update events.published set "StatusName" = 'Succeeded', "ExpiresAt" = localtimestamp + interval '7 days'""");
        using (var kafka = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = await server.KafkaAsync() }).Build())
        {
            await kafka.DeleteTopicsAsync([$"{stage.Name}.payments.stepped"], new DeleteTopicsOptions { OperationTimeout = TimeSpan.FromSeconds(30) });
        }

        await stage.StartWorkerAsync();
        Assert.Equal("6 events go to Kafka again. The worker sends them within seconds, if it is running.", (await stage.CommandAsync("send-again")).Trim());

        foreach (var payment in lost)
        {
            await stage.IsHandledAsync(payment);
        }

        await stage.IsHandledAsync(told, times: 2);
        Assert.Equal(["\u20661\u2069", "\u20662\u2069", "\u20663\u2069"], phone.Got.Select(got => got.Title.Split(' ')[3]).Order(StringComparer.Ordinal));

        // And once more, although nothing was lost. By now they also have a second phone, which hears nothing of old payments.
        var second = await stage.SwitchOnAsync(recipient);
        await stage.CommandAsync("send-again");
        await stage.IsHandledAsync(told, times: 3);
        await stage.IsHandledAsync(lost[1], times: 2);
        Assert.Equal((3, 0), (phone.Got.Length, second.Got.Length));
    }

    /// <summary>
    /// The worker was away. Meanwhile the money arrived, and a part of it went back in two pieces. "You got 750, it is in your account" isn't true any more, so
    /// nobody hears it. What they hear has to be complete without it: each piece, out of how much, and from or to whom. And a receipt that would be wrong
    /// doesn't go out.
    /// </summary>
    [Fact]
    public async Task After_an_outage_people_hear_of_each_part_that_went_back_and_no_longer_that_all_of_it_arrived()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_back_while_away");
        var (payer, recipient, phone) = await stage.NewPairAsync();
        var phoneOfPayer = await stage.SwitchOnAsync(payer);
        var (address, other) = (await stage.GetReceiptsAsync(payer.Browser), await stage.GetReceiptsAsync(recipient.Browser));
        await stage.StopWorkerAsync();
        var payment = await stage.PayAsync(payer, recipient, 75_000);
        await stage.GoesBackAsync(payment, 30_000);
        await stage.GoesBackAsync(payment, 10_000);

        await stage.StartWorkerAsync();
        await stage.IsHandledAsync(payment);
        await stage.IsBackHandledAsync(payment, 4);

        Assert.Equal(["أموال تجريبية: عادت إليك \u2066100\u2069 ليرة", "أموال تجريبية: عادت إليك \u2066300\u2069 ليرة"], phoneOfPayer.Got.Select(got => got.Title).Order(StringComparer.Ordinal));
        Assert.Equal(["أموال تجريبية: عادت \u2066100\u2069 ليرة من حسابك إلى المرسل", "أموال تجريبية: عادت \u2066300\u2069 ليرة من حسابك إلى المرسل"], phone.Got.Select(got => got.Title).Order(StringComparer.Ordinal));
        Assert.All(phoneOfPayer.Got, got => Assert.Equal($"كنت قد أرسلت \u2066750\u2069 ليرة إلى \u2068{recipient.Name}\u2069. هذا جزء منها، وهو في حسابك من جديد.", got.Body));
        Assert.All(phone.Got, got => Assert.Equal($"كانت قد وصلتك \u2066750\u2069 ليرة من \u2068{payer.Name}\u2069، وهذا جزء منها.", got.Body));
        // The payer gets an email for each part. The recipient has no receipt that could be wrong, so there is none for them.
        Assert.Equal((3, 1), (stage.Mail.To(address).Length, stage.Mail.To(other).Length));
        Assert.All(stage.Mail.To(address)[1..], email => Assert.Contains("كنت قد أرسلت \u2066750\u2069 ليرة", email.Text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_was_published_stays_for_seven_days()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_kept_events");
        var (payer, recipient, _) = await stage.NewPairAsync();
        await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, 100));

        Assert.Equal("Succeeded 7", await stage.AskAsync("""select string_agg(distinct concat_ws(' ', "StatusName", round(extract(epoch from "ExpiresAt" - "Added") / 86400)), ', ') from events.published"""));
    }

    /// <summary>While a release goes out, two workers run for a moment. And Kafka can give the same event to both, or twice to one.</summary>
    [Fact]
    public async Task The_same_event_twenty_times_at_once_sends_one_message()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_twenty_events", isWorking: false);
        var (payer, recipient, phone) = await stage.NewPairAsync();
        var payment = await stage.PayAsync(payer, recipient, 100);
        await stage.AskAsync(
            """
            insert into events.published ("Id", "Version", "Name", "Content", "Retries", "Added", "StatusName")
            select "Id" + n, "Version", "Name", "Content", "Retries", "Added", "StatusName" from events.published, generate_series(1, 19) n where "Content" like '%completed%'
            """);

        await stage.StartWorkerAsync();
        await stage.IsHandledAsync(payment, times: 20);

        Assert.Equal((1, 1), (phone.Got.Length, phone.Tries));
    }

    /// <summary>Nobody has to find it in a log: the number stays up until somebody has looked.</summary>
    [Fact]
    public async Task What_keeps_failing_is_set_aside_until_somebody_tries_it_again()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_set_aside", isWorking: false);
        (string, string)[] impatient = [("Events:GiveUpAfter", "00:00:02")];
        await stage.StartWorkerAsync(impatient);
        var (payer, recipient, phone) = await stage.NewPairAsync();
        phone.Answers = response => response.StatusCode = StatusCodes.Status403Forbidden;
        using var metrics = new EventMetrics(stage.Worker.Services);

        var payment = await stage.PayAsync(payer, recipient, 100, "العشاء");
        await WorkerStage.UntilAsync(
            () => Task.FromResult(stage.Log.All.Any(line => line.Contains("was tried too often, and is set aside", StringComparison.Ordinal))), () => Task.FromResult("Nothing is set aside."));
        await WorkerStage.UntilAsync(() => Task.FromResult(metrics.Read("payzo.events.set_aside") == 1), () => Task.FromResult($"{metrics.Read("payzo.events.set_aside")} are said to be set aside."));

        // It names the payment, and nobody.
        var listed = await stage.CommandAsync("set-aside", impatient);
        Assert.Contains($"{payment}", listed, StringComparison.Ordinal);
        Assert.Contains("Not everybody was told.", listed, StringComparison.Ordinal);
        foreach (var secret in (string[])[payer.Name, recipient.Name, payer.Phone[4..], recipient.Phone[4..], phone.Path, "العشاء"])
        {
            Assert.DoesNotContain(secret, listed, StringComparison.Ordinal);
        }

        phone.Answers = null;
        stage.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal("1 events are tried again, if the worker is running.", (await stage.CommandAsync("try-again", impatient)).Trim());
        Assert.Single(await WorkerStage.GotAsync(phone));
        await stage.IsHandledAsync(payment);
        Assert.Equal("Nothing is set aside.", (await stage.CommandAsync("set-aside", impatient)).Trim());
    }

    /// <summary>A worker that is stopped in the middle, or a provider that never answers, must not lose the message.</summary>
    [Fact]
    public async Task A_worker_that_stops_while_it_sends_leaves_the_message_to_the_next_one()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_stopped_worker");
        var (payer, recipient, phone) = await stage.NewPairAsync();
        var isAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var goesOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        phone.Waits = async () =>
        {
            isAsked.TrySetResult();
            await goesOn.Task;
        };

        var payment = await stage.PayAsync(payer, recipient, 100);
        await isAsked.Task.WaitAsync(TimeSpan.FromSeconds(30), Cancelled);
        await stage.StopWorkerAsync();
        phone.Waits = null;
        goesOn.SetResult();
        Assert.Equal("0", await stage.AskAsync("""select count(*) from events.received where "StatusName" = 'Succeeded' and "Content" like '%completed%'"""));

        stage.Clock.Advance(TimeSpan.FromMinutes(5));
        await stage.StartWorkerAsync();
        await stage.IsHandledAsync(payment);

        Assert.Equal("1", await stage.AskAsync("select count(*) from notifications.messages where sent_at is not null"));
    }

    /// <summary>Whoever reads Kafka, or steals its disk, learns that something happened to a payment, and nothing about anybody.</summary>
    [Fact]
    public async Task There_is_nothing_about_people_in_an_event()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_events_without_people");
        var (payer, recipient, _) = await stage.NewPairAsync();
        var payment = await stage.PayAsync(payer, recipient, 125_050, "العشاء");
        await stage.IsHandledAsync(payment);
        await stage.GoesBackAsync(payment, 30_099);
        await stage.IsBackHandledAsync(payment, 2);
        var people = await stage.AskAsync($"select concat_ws(' ', customer_id, recipient_id) from payments.payments where id = '{payment}'");

        var all = await ReadKafkaAsync($"{stage.Name}.payments.stepped", 2);
        all.AddRange(await ReadKafkaAsync($"{stage.Name}.payments.money-back", 2));
        all.Add(await stage.AskAsync("""select string_agg(p."Content", ' ') from events.published p"""));
        all.Add(await stage.AskAsync("""select string_agg(r."Content", ' ') from events.received r"""));

        Assert.All(all, text => Assert.Contains($"{payment}", text, StringComparison.Ordinal));
        foreach (var secret in (string[])[.. people.Split(' '), payer.Name, recipient.Name, payer.Phone[4..], recipient.Phone[4..], payer.AccountNumber, recipient.AccountNumber, "125050", "30099", "العشاء"])
        {
            Assert.All(all, text => Assert.DoesNotContain(secret, text, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// The servers answer the internet. A mistake there must not reach what only the worker needs, and the worker has nothing of what only
    /// the servers need.
    /// </summary>
    [Fact]
    public async Task The_worker_and_the_servers_can_each_do_only_their_own_part()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_two_users", isWorking: false);
        var (payer, recipient, _) = await stage.NewPairAsync();
        var payment = await stage.PayAsync(payer, recipient, 100);
        var other = await stage.PayAsync(recipient, payer, 200);
        var ids = await stage.AskAsync($"select concat_ws(' ', customer_id, recipient_id) from payments.payments where id = '{payment}'");

        // The worker sees the one payment that an event names, and of it only whose it is.
        await using var worker = await OpenAsync(server.WorkerDatabase(stage.Name));
        await using (await worker.BeginTransactionAsync(Cancelled))
        {
            Assert.Equal("0", await AskAsync(worker, "select count(id) from payments.payments"));
            await AskAsync(worker, $"select set_config('payzo.announced_payment', '{payment}', true)");
            Assert.Equal(ids, await AskAsync(worker, "select string_agg(concat_ws(' ', customer_id, recipient_id), ', ') from payments.payments"));
            Assert.Equal("0", await AskAsync(worker, "select count(*) from payments.records")); // for that it has to say for whom
            await AskAsync(worker, $"select set_config('payzo.customer_id', '{ids.Split(' ')[0]}', true)");
            Assert.Equal("2", await AskAsync(worker, "select count(*) from payments.records"));
            Assert.Equal("0", await AskAsync(worker, "select count(*) from payments.money_back"));
        }

        string[] notForTheWorker =
        [
            "select amount from payments.payments", "select key_hash from accounts.sessions", "select 1 from accounts.customers", "select 1 from accounts.passkeys",
            "select 1 from banks.linked_accounts", "select 1 from ledger.entries", "select 1 from payments.intents", "update payments.records set state = 'completed'",
            "insert into payments.money_back (id) values (gen_random_uuid())", "update payments.money_back set amount = 1", "delete from payments.money_back",
            "insert into notifications.phones values (gen_random_uuid(), gen_random_uuid(), 'x', 'x', 'x', now())", "update events.published set \"Name\" = 'x'",
            "insert into events.published (\"Id\") values (1)", "insert into security.data_protection_keys (xml) values ('x')",
            "insert into notifications.emails (customer_id) values (gen_random_uuid())", "update notifications.emails set address = 'x'", "delete from notifications.emails",
            "insert into notifications.new_emails (customer_id) values (gen_random_uuid())", "update notifications.new_emails set address = 'x'",
            "update notifications.new_emails set tries = 0",
        ];
        Assert.All(notForTheWorker, sql => Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, RefusalOf(worker, sql)));

        await using var app = await OpenAsync(new NpgsqlConnectionStringBuilder(server.AppDatabase) { Database = stage.Name }.ConnectionString);
        await using (await app.BeginTransactionAsync(Cancelled))
        {
            await AskAsync(app, $"select set_config('payzo.announced_payment', '{other}', true)");
            Assert.Equal("0", await AskAsync(app, "select count(*) from payments.payments"));
        }

        string[] notForTheServers =
        [
            "select 1 from events.published", "update events.published set \"Retries\" = 0", "delete from events.published", "select 1 from events.received",
            "select 1 from notifications.notices", "select 1 from notifications.messages",
        ];
        Assert.All(notForTheServers, sql => Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, RefusalOf(app, sql)));

        static string? RefusalOf(NpgsqlConnection connection, string sql)
        {
            using var command = new NpgsqlCommand(sql, connection);
            return Record.Exception(() => { command.ExecuteNonQuery(); }) is PostgresException error ? error.SqlState : null;
        }
    }

    [Fact]
    public async Task The_worker_has_no_endpoints_for_the_app()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_worker_doors");

        Assert.Equal(HttpStatusCode.OK, (await stage.Worker.Http.GetAsync("/health/ready", Cancelled)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stage.Worker.Http.GetAsync("/api/v1/session", Cancelled)).StatusCode);
    }

    [Fact]
    public async Task Without_an_address_for_Kafka_a_worker_does_not_start_and_a_server_does_not_mind()
    {
        Assert.Contains("ConnectionStrings:Kafka is missing", await server.RefusesToStartAsync(("RunsAs", "Worker")), StringComparison.Ordinal);
        Assert.Contains("RunsAs", await server.RefusesToStartAsync(("RunsAs", "Nonsense")), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await server.Http.GetAsync("/health/ready", Cancelled)).StatusCode); // none of the tests' servers has one
    }

    private async Task<List<string>> ReadKafkaAsync(string topic, int count)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = await server.KafkaAsync(),
            GroupId = $"{topic}-thief",
            AutoOffsetReset = AutoOffsetReset.Earliest,
        }).Build();
        consumer.Subscribe(topic);
        var read = new List<string>();
        while (read.Count < count)
        {
            var one = consumer.Consume(TimeSpan.FromSeconds(30));
            Assert.NotNull(one);
            read.Add($"{one.Message.Key} {string.Join(' ', one.Message.Headers.Select(header => Encoding.UTF8.GetString(header.GetValueBytes() ?? [])))} {Encoding.UTF8.GetString(one.Message.Value)}");
        }

        consumer.Close();
        return read;
    }

    private static async Task<NpgsqlConnection> OpenAsync(string database)
    {
        var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Cancelled);
        return connection;
    }

    private static async Task<string> AskAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return $"{await command.ExecuteScalarAsync(Cancelled)}";
    }
}
