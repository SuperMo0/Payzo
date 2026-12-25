using Microsoft.AspNetCore.Http;
using Payzo.Server.Modules.Payments;

namespace Payzo.Server.Tests.Notifications;

/// <summary>One thing goes wrong, and everybody else hears of their payments all the same.</summary>
public sealed class TroubleTests(PayzoServer server)
{
    /// <summary>
    /// The same worker, from before the outage until after it. In <see cref="EventTests"/> each outage ends with a new one.
    /// </summary>
    [Fact]
    public async Task A_worker_lives_through_an_outage_of_Kafka_and_says_once_that_it_is_over()
    {
        await using var kafka = await PayzoServer.StartKafkaAsync();
        await using var stage = await WorkerStage.StartAsync(server, "payzo_outage", isWorking: false);
        await stage.StartWorkerAsync(("ConnectionStrings:Kafka", kafka.GetBootstrapAddress()), ("Logging:LogLevel:Payzo.Server.Events", "Information"));
        var (payer, recipient, phone) = await stage.NewPairAsync();
        await stage.PayAsync(payer, recipient, 100);
        await WorkerStage.GotAsync(phone);

        await kafka.PauseAsync(TestContext.Current.CancellationToken);
        await stage.PayAsync(payer, recipient, 200);
        await WorkerStage.UntilAsync(() => Task.FromResult(HowOften("Kafka takes no events") > 0), () => Task.FromResult("Nobody says that Kafka is down."));
        await stage.PayAsync(payer, recipient, 300);
        Assert.Single(phone.Got);
        await kafka.UnpauseAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["\u20661\u2069", "\u20662\u2069", "\u20663\u2069"], (await WorkerStage.GotAsync(phone, 3)).Select(got => got.Title.Split(' ')[3]).Order(StringComparer.Ordinal));
        Assert.Equal((1, 1), (HowOften("Kafka takes no events"), HowOften("Kafka takes events again")));

        int HowOften(string what) => stage.Log.All.Count(line => line.StartsWith(what, StringComparison.Ordinal));
    }

    /// <summary>One for each hand that the worker has. If each of them listened to the end, nobody would hear anything any more.</summary>
    [Fact]
    public async Task Twelve_answers_that_never_end_hold_up_nobody()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_endless_answers");
        // Two of them, because nobody can type their PIN more than ten times in a minute. And two services, because nobody asks one any more
        // after ten failures.
        var (payers, recipients) = (new[] { await stage.NewPersonAsync(), await stage.NewPersonAsync() }, new[] { await stage.NewPersonAsync(), await stage.NewPersonAsync() });
        PretendPhone[] phones =
        [
            await stage.SwitchOnAsync(recipients[0], phone: stage.Push.NewPhone("web.push.apple.com")),
            await stage.SwitchOnAsync(recipients[1], phone: stage.Push.NewPhone("updates.push.services.mozilla.com")),
        ];
        foreach (var phone in phones)
        {
            (phone.Answers, phone.NeverStopsTalking) = (response => response.StatusCode = StatusCodes.Status503ServiceUnavailable, true);
        }

        for (var tries = 1; tries <= 12; tries++)
        {
            await stage.PayAsync(payers[tries % 2], recipients[tries % 2], 100 * tries);
            await WorkerStage.UntilAsync(() => Task.FromResult(phones.Sum(phone => phone.Tries) >= tries), () => Task.FromResult($"There were only {phones.Sum(phone => phone.Tries)} tries."));
        }

        var (_, other, good) = await stage.NewPairAsync();
        await stage.PayAsync(payers[0], other, 1_300);

        Assert.Single(await WorkerStage.GotAsync(good));
    }

    /// <summary>CAP tries 200 events again in one go, and by itself always the same ones.</summary>
    [Fact]
    public async Task Hundreds_of_messages_that_cannot_be_sent_hold_up_no_other()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_many_waiting", isWorking: false);
        await stage.StartWorkerAsync(("Events:TryAgainEvery", "00:00:05"));
        var (payer, recipient, broken) = await stage.NewPairAsync();
        broken.Answers = response => response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        var stuck = await stage.PayAsync(payer, recipient, 100);
        await stage.UntilTriedAsync(stuck, 3);
        await stage.AskAsync(
            $"""
            insert into events.received ("Id", "Version", "Name", "Group", "Content", "Retries", "Added", "ExpiresAt", "StatusName")
            select n, "Version", "Name", "Group", "Content", 10, "Added" - interval '1 hour', "ExpiresAt", "StatusName"
            from events.received, generate_series(1, 220) n where "Content" like '%{stuck}","Step":"completed"%'
            """);

        var (_, other, phone) = await stage.NewPairAsync();
        phone.Answers = broken.Answers;
        await stage.UntilTriedAsync(await stage.PayAsync(payer, other, 200), 3);
        phone.Answers = null;
        stage.Clock.Advance(TimeSpan.FromMinutes(2));

        Assert.Single(await WorkerStage.GotAsync(phone));
    }

    /// <summary>If Google says that it will never take this message, there is no use in asking for a day, or in waking somebody up.</summary>
    [Fact]
    public async Task A_message_that_nobody_will_ever_take_is_dropped_after_a_few_tries()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_refused_message");
        var (payer, recipient, phone) = await stage.NewPairAsync();
        phone.Answers = response => response.StatusCode = StatusCodes.Status413PayloadTooLarge;

        var payment = await stage.PayAsync(payer, recipient, 100);
        await stage.UntilLaterAsync(() => phone.Tries >= 3, () => $"There were only {phone.Tries} tries.");
        await stage.IsHandledAsync(payment);
        Assert.Equal(3, phone.Tries);

        // The phone isn't to blame, and gets the next one.
        phone.Answers = null;
        await stage.PayAsync(payer, recipient, 200);
        Assert.Single(await WorkerStage.GotAsync(phone));
    }

    /// <summary>
    /// While a release brings a new key, a new server can give it to phones that an old worker can't send anything to yet. These must not be
    /// forgotten: the app would have to be opened before they get anything again.
    /// </summary>
    [Fact]
    public async Task A_phone_whose_key_the_worker_does_not_know_yet_gets_its_message_later()
    {
        var newer = KeysTests.NewEllipticCertificate();
        await using var stage = await WorkerStage.StartAsync(server, "payzo_newer_key", isWorking: true, ("Keys:Push:0", newer), ("Keys:Push:1", PayzoServer.Push));
        var (payer, recipient, phone) = await stage.NewPairAsync();

        await stage.UntilTriedAsync(await stage.PayAsync(payer, recipient, 100), 3);
        Assert.Equal(0, phone.Tries);
        await stage.StopWorkerAsync();
        await stage.StartWorkerAsync(("Keys:Push:1", newer));
        stage.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Single(await WorkerStage.GotAsync(phone));
    }

    /// <summary>It waits, and the operator sees that something waits. Kafka itself is well, and the others go on.</summary>
    [Fact]
    public async Task An_event_that_Kafka_does_not_take_holds_up_no_other()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_refused_event", isWorking: false);
        var (payer, recipient, phone) = await stage.NewPairAsync();
        await stage.PayAsync(payer, recipient, 100);
        // Kafka takes up to a megabyte.
        await AddOlderEventAsync(stage, """jsonb_set("Content"::jsonb, '{Value,Step}', to_jsonb(repeat('x', 2000000)))::text""");

        await stage.StartWorkerAsync();

        Assert.Single(await WorkerStage.GotAsync(phone));
        using var metrics = new EventMetrics(stage.Worker.Services);
        await WorkerStage.UntilAsync(() => Task.FromResult(metrics.Read("payzo.events.unpublished") == 1), () => Task.FromResult($"{metrics.Read("payzo.events.unpublished")} events are said to be waiting."));
        Assert.DoesNotContain(stage.Log.All, line => line.StartsWith("Kafka takes no events", StringComparison.Ordinal));
        Assert.Single(stage.Log.All, line => line.Contains("Kafka doesn't take event 1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_event_that_nobody_can_read_is_set_aside_and_holds_up_no_other()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_unreadable_event", isWorking: false);
        var (payer, recipient, phone) = await stage.NewPairAsync();
        await stage.PayAsync(payer, recipient, 100);
        await AddOlderEventAsync(stage, "'nonsense'");

        await stage.StartWorkerAsync();

        Assert.Single(await WorkerStage.GotAsync(phone));
        using var metrics = new EventMetrics(stage.Worker.Services);
        await WorkerStage.UntilAsync(() => Task.FromResult(metrics.Read("payzo.events.set_aside") == 1), () => Task.FromResult($"{metrics.Read("payzo.events.set_aside")} are said to be set aside."));
        Assert.EndsWith("payments.stepped nonsense", (await stage.CommandAsync("set-aside")).Trim(), StringComparison.Ordinal);

        // Somebody repairs it.
        await stage.AskAsync("""update events.published set "Content" = (select "Content" from events.published where "Id" <> 1 limit 1) where "Id" = 1""");
        Assert.Equal("1 events are tried again, if the worker is running.", (await stage.CommandAsync("try-again")).Trim());
        await WorkerStage.UntilAsync(async () => await stage.AskAsync("""select "StatusName" from events.published where "Id" = 1""") == "Succeeded", () => Task.FromResult("It isn't tried again."));
    }

    /// <summary>No event is that old, so the same one can't come again. The clean-up is done while somebody is told, and must not get in the way of that.</summary>
    [Fact]
    public async Task What_people_were_told_is_forgotten_after_sixty_days()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_old_notices");
        var (payer, recipient, phone) = await stage.NewPairAsync();
        await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, 100));
        Assert.Single(phone.Got);
        Assert.Equal("4 1", await CountAsync()); // one for each of the two, about their phones and about an email that neither has

        stage.Clock.Advance(TimeSpan.FromDays(61));
        var later = await stage.PayAsync(payer, recipient, 200);
        await stage.IsHandledAsync(later);

        Assert.Equal("4 0", await CountAsync()); // nobody is signed in any more after 61 days without the app
        Assert.Equal($"{later}", await stage.AskAsync("select string_agg(distinct about_id::text, ' ') from notifications.notices"));

        Task<string> CountAsync() => stage.AskAsync("select concat_ws(' ', (select count(*) from notifications.notices), (select count(*) from notifications.messages))");
    }

    /// <summary>Event 1, like the last one of a payment and older than all others, but with another content.</summary>
    private static Task<string> AddOlderEventAsync(WorkerStage stage, string content) => stage.AskAsync(
        $"""
        insert into events.published ("Id", "Version", "Name", "Content", "Retries", "Added", "StatusName")
        select 1, "Version", "Name", {content}, 0, "Added" - interval '1 minute', "StatusName" from events.published where "Content" like '%completed%' limit 1
        """);
}
