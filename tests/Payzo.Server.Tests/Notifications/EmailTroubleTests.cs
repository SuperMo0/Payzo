using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Notifications;

/// <summary>What happens when the provider of our emails is down, silent or says no: nobody else notices, and nobody gets anything twice.</summary>
public sealed class EmailTroubleTests(PayzoServer server)
{
    /// <summary>And the other way round.</summary>
    [Fact]
    public async Task While_emails_cannot_be_sent_phones_get_their_notifications_and_receipts_come_later_once()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_mail_is_down");
        var (payer, recipient, phone) = await stage.NewPairAsync();
        var address = await stage.GetReceiptsAsync(recipient.Browser);

        stage.Mail.Answers = (_, _) => "421 4.3.2 Not now";
        var first = await stage.PayAsync(payer, recipient, 100);
        Assert.Single(await WorkerStage.GotAsync(phone));
        await stage.UntilTriedAsync(first, 5); // the event has come again some times, and the provider is left alone for a while
        Assert.Contains(stage.Log.All, line => line.Contains("Couldn't send message", StringComparison.Ordinal) && line.Contains("421", StringComparison.Ordinal));

        // Now the phones have trouble, and the emails work again.
        stage.Mail.Answers = null;
        phone.Answers = response => response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        stage.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Contains("\u20661\u2069", (await stage.MailAsync(address, 2))[1].Subject, StringComparison.Ordinal);
        await stage.IsHandledAsync(first);
        var second = await stage.PayAsync(payer, recipient, 200);
        await stage.MailAsync(address, 3);
        // Before the clock moves, the worker has to have heard that it was taken.
        await WorkerStage.UntilAsync(
            async () => await stage.AskAsync("select count(*) from notifications.messages where phone_id is null and sent_at is not null") == "3",
            () => Task.FromResult("The worker hasn't noted that the receipt was sent."));
        phone.Answers = null;
        stage.Clock.Advance(TimeSpan.FromMinutes(2));
        await stage.IsHandledAsync(second);

        // Everything of the last days once more: nobody gets anything again, and an address that was added since hears nothing of it.
        var late = await stage.GetReceiptsAsync(payer.Browser);
        await stage.CommandAsync("send-again");
        await stage.IsHandledAsync(first, times: 2);
        await stage.IsHandledAsync(second, times: 2);
        await stage.CodesAreHandledAsync();
        Assert.Equal((3, 2, 1), (stage.Mail.To(address).Length, phone.Got.Length, stage.Mail.To(late).Length));
    }

    [Fact]
    public async Task The_same_event_twenty_times_at_once_sends_one_receipt()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_twenty_receipts");
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var address = await stage.GetReceiptsAsync(recipient.Browser);
        await stage.StopWorkerAsync();
        var payment = await stage.PayAsync(payer, recipient, 100);
        await stage.AskAsync(
            """
            insert into events.published ("Id", "Version", "Name", "Content", "Retries", "Added", "StatusName")
            select "Id" + n, "Version", "Name", "Content", "Retries", "Added", "StatusName" from events.published, generate_series(1, 19) n where "Content" like '%completed%'
            """);

        await stage.StartWorkerAsync();
        await stage.IsHandledAsync(payment, times: 20);

        Assert.Equal((2, 2), (stage.Mail.To(address).Length, stage.Mail.TriesFor(address)));
    }

    /// <summary>
    /// The worker has twelve hands. If each of them listened to a mail server that says nothing, or never ends, nobody would hear anything any
    /// more.
    /// </summary>
    [Theory]
    [InlineData("payzo_silent_mail", PretendMailServer.Silence)]
    [InlineData("payzo_endless_mail", PretendMailServer.Endless)]
    public async Task A_mail_server_that_is_silent_or_never_stops_talking_holds_up_nobody(string name, string answer)
    {
        await using var stage = await WorkerStage.StartAsync(server, name);
        // Two of them, because nobody can type their PIN more than ten times in a minute.
        var payers = new[] { await stage.NewPersonAsync(), await stage.NewPersonAsync() };
        var (_, recipient, phone) = await stage.NewPairAsync();
        var address = await stage.GetReceiptsAsync(recipient.Browser);

        stage.Mail.Answers = (_, _) => answer;
        var payments = new List<Guid>();
        for (var i = 1; i <= 14; i++)
        {
            payments.Add(await stage.PayAsync(payers[i % 2], recipient, 100 * i));
        }

        await WorkerStage.GotAsync(phone, 14);
        Assert.InRange(stage.Mail.MostOpen, 1, 4);

        // It is well again. Whoever still waits for an answer from before gives up after twenty seconds.
        stage.Mail.Answers = null;
        if (answer == PretendMailServer.Silence)
        {
            Assert.InRange(stage.Mail.Open, 1, 4);
            stage.Clock.Advance(TimeSpan.FromSeconds(21));
        }

        await WorkerStage.UntilAsync(() => Task.FromResult(stage.Mail.Open == 0), () => Task.FromResult($"{stage.Mail.Open} connections are still open."));

        // And all receipts come. One can come twice under the same name, if the clock jumps just when they have it and before they say so.
        int Different() => stage.Mail.To(address).Select(email => email.Header("Message-Id")).Distinct().Count();
        await stage.UntilLaterAsync(() => Different() == 15, () => $"{Different()} different emails came.");
    }

    /// <summary>
    /// The provider has the email, and its answer gets lost. Nobody can know that, so it goes out again. A receipt then has the same name, by which
    /// many mailboxes know that they have it. An email with a code must not have it: its code is a new one.
    /// </summary>
    [Fact]
    public async Task If_the_answer_gets_lost_a_receipt_comes_again_under_the_same_name_and_of_two_codes_the_second_counts()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_lost_answer");
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var address = await stage.GetReceiptsAsync(recipient.Browser);

        var isLost = true;
        stage.Mail.Answers = (command, _) => command == "." && isLost ? PretendMailServer.Silence : null;
        await stage.PayAsync(payer, recipient, 100);
        await stage.MailAsync(address, 2);
        await OnceMoreAsync(address, 3);
        var receipts = stage.Mail.To(address)[1..];
        Assert.Equal(receipts[0].Header("Message-Id"), receipts[1].Header("Message-Id"));
        Assert.Equal(receipts[0].Text, receipts[1].Text);

        isLost = true;
        var other = WorkerStage.NewAddress();
        await WorkerStage.AddEmailAsync(payer.Browser, other);
        await stage.MailAsync(other);
        await OnceMoreAsync(other, 2);
        var codes = stage.Mail.To(other);
        Assert.NotEqual(codes[0].Header("Message-Id"), codes[1].Header("Message-Id"));
        Assert.Equal(HttpStatusCode.NoContent, (await WorkerStage.TypeCodeAsync(payer.Browser, codes[1].Code)).Status);

        // The worker waits 30 seconds for this last answer. Then it waits for half a minute, or for a minute if too many have failed.
        async Task OnceMoreAsync(string to, int count)
        {
            var failed = stage.Failed;
            isLost = false;
            stage.Clock.Advance(TimeSpan.FromSeconds(31));
            await WorkerStage.UntilAsync(() => Task.FromResult(stage.Failed > failed), () => Task.FromResult("The worker still waits for an answer."));
            stage.Clock.Advance(TimeSpan.FromSeconds(95));
            await stage.MailAsync(to, count);
        }
    }

    /// <summary>
    /// The provider has the email each time, and the line breaks before it says so. So each of these can have arrived: they count like any other, and
    /// after three there are no more.
    /// </summary>
    [Fact]
    public async Task An_email_whose_answer_is_always_lost_goes_out_three_times_and_each_counts()
    {
        var redis = server.RedisOfItsOwn;
        await using var stage = await WorkerStage.StartAsync(server, "payzo_answers_always_lost", isWorking: false, redis);
        await stage.StartWorkerAsync(redis, ("Email:MostADay", "9"), ("Email:KeptForCodes", "4"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var address = await stage.GetReceiptsAsync(recipient.Browser); // 1

        stage.Mail.Answers = (command, _) => command == "." ? PretendMailServer.HangsUp : null;
        var lost = await stage.PayAsync(payer, recipient, 100); // 2 to 4
        await UntilThreeMoreAsync(address, 1);
        await stage.IsHandledAsync(lost);
        Assert.Equal(4, stage.Mail.To(address).Length);

        // For receipts there are five places, so now there is one more.
        stage.Mail.Answers = null;
        stage.Clock.Advance(TimeSpan.FromSeconds(61)); // after so many failures nobody asks the provider for a minute
        await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, 200)); // 5
        await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, 300));
        Assert.Equal(5, stage.Mail.To(address).Length);
        Assert.Single(stage.Log.All, line => line.StartsWith("No more receipts go out by email until tomorrow", StringComparison.Ordinal));

        // An address gets three codes a day, and these were three. The last one works.
        stage.Mail.Answers = (command, _) => command == "." ? PretendMailServer.HangsUp : null;
        var (one, other) = (WorkerStage.NewAddress(), await SignUpAsync(stage));
        await WorkerStage.AddEmailAsync(payer.Browser, one); // 6 to 8
        await UntilThreeMoreAsync(one, 0);
        await stage.CodesAreHandledAsync();
        stage.Mail.Answers = null;
        stage.Clock.Advance(TimeSpan.FromSeconds(61));
        await WorkerStage.AddEmailAsync(other, one);
        await stage.CodesAreHandledAsync();
        Assert.Equal(3, stage.Mail.To(one).Length);
        await WorkerStage.UntilCodeIsAsync(payer.Browser, "sent");
        Assert.Equal(HttpStatusCode.NoContent, (await WorkerStage.TypeCodeAsync(payer.Browser, stage.Mail.To(one)[2].Code)).Status);

        Task UntilThreeMoreAsync(string to, int before) => stage.UntilLaterAsync(
            () => stage.Mail.To(to).Length >= before + 3, () => $"{stage.Mail.To(to).Length} emails came.", step: TimeSpan.FromSeconds(61));
    }

    /// <summary>
    /// Whoever has given everything away can only wait. If the worker gave up as early as at any other step, or somebody else took the message
    /// meanwhile, a provider that looks at each email for a while would get all of them several times.
    /// </summary>
    [Fact]
    public async Task The_answer_after_an_email_can_take_longer_than_any_other()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_slow_answer");
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var address = await stage.GetReceiptsAsync(recipient.Browser);
        var waiting = new ConcurrentQueue<string>();
        using var goesOn = new SemaphoreSlim(0);
        stage.Mail.Answers = (command, _) =>
        {
            if (command is "MAIL" or ".")
            {
                waiting.Enqueue(command);
                goesOn.Wait(TimeSpan.FromSeconds(45));
            }

            return null;
        };

        var payment = await stage.PayAsync(payer, recipient, 100);
        foreach (var (step, seconds) in ((string, int)[])[("MAIL", 15), (".", 25)])
        {
            await WorkerStage.UntilAsync(() => Task.FromResult(waiting.Contains(step)), () => Task.FromResult($"Nobody waits for an answer to {step}."));
            stage.Clock.Advance(TimeSpan.FromSeconds(seconds));
            await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken); // whoever gives up does it now, and somebody else would take over
            goesOn.Release();
        }

        await stage.IsHandledAsync(payment);
        Assert.Equal(["MAIL", "."], waiting); // nobody else has begun to send it
        Assert.Equal((2, 0), (stage.Mail.To(address).Length, stage.Failed));
    }

    /// <summary>
    /// Only what the provider says about the mailbox itself counts against an address (RFC 3463). If our own account there has trouble, it says no
    /// to everybody, and nobody must have to type a code again because of that.
    /// </summary>
    [Fact]
    public async Task An_address_that_takes_no_mail_is_left_alone_until_somebody_confirms_it_again()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_refused_address");
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var address = await stage.GetReceiptsAsync(recipient.Browser);
        var triesBefore = stage.Mail.TriesFor(address);

        // Trouble of ours: three tries, and then this one is dropped. The address stays.
        foreach (var refusal in (string[])["550 5.7.1 Relaying denied", "550 No", "553 5.1.8 Bad sender domain", "550 5.4.5 Daily quota exceeded"])
        {
            stage.Mail.Answers = (command, _) => command == "RCPT" ? refusal : null;
            var refused = await stage.PayAsync(payer, recipient, 100);
            triesBefore += 3;
            await stage.UntilLaterAsync(() => stage.Mail.TriesFor(address) >= triesBefore, () => $"There were only {stage.Mail.TriesFor(address)} tries, and not {triesBefore}.");
            await stage.IsHandledAsync(refused);
            Assert.Equal(triesBefore, stage.Mail.TriesFor(address));
            Assert.True((await WorkerStage.EmailsOfAsync(recipient.Browser)).Email.GetProperty("takesMail").GetBoolean(), refusal);
        }

        // The mailbox is gone.
        stage.Mail.Answers = (command, rest) => command == "RCPT" && rest.Contains(address, StringComparison.Ordinal) ? $"550 5.1.1 <{address}> No such mailbox" : null;
        await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, 200));
        await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, 300));
        Assert.Equal(triesBefore + 1, stage.Mail.TriesFor(address));
        Assert.False((await WorkerStage.EmailsOfAsync(recipient.Browser)).Email.GetProperty("takesMail").GetBoolean());
        Assert.DoesNotContain(stage.Log.All, line => line.Contains(address, StringComparison.OrdinalIgnoreCase)); // the provider has said it in its answer

        // By now the worker is hours ahead, and would take a new code for one that nobody waits for any more.
        await stage.StopWorkerAsync();
        stage.Clock.AdjustTime(DateTimeOffset.UtcNow);
        await stage.StartWorkerAsync();

        // Somebody mistypes theirs, and hears it at once.
        await WorkerStage.AddEmailAsync(payer.Browser, address);
        await WorkerStage.UntilCodeIsAsync(payer.Browser, "refused");
        Assert.Equal(triesBefore + 2, stage.Mail.TriesFor(address));

        // It is there again.
        stage.Mail.Answers = null;
        await using var later = stage.StartServer(new FakeTimeProvider(DateTimeOffset.UtcNow.AddMinutes(1)));
        await stage.GetReceiptsAsync(recipient.Browser.Copy(later.Http), address);
        Assert.True((await WorkerStage.EmailsOfAsync(recipient.Browser)).Email.GetProperty("takesMail").GetBoolean());
        await stage.PayAsync(payer, recipient, 400);
        Assert.Contains("\u20664\u2069", (await stage.MailAsync(address, 3))[2].Subject, StringComparison.Ordinal);
    }

    /// <summary>Nothing arrives there, so it uses up nothing. Otherwise the second one would hear "sent", and know that there was a first one.</summary>
    [Fact]
    public async Task Everybody_hears_that_an_address_does_not_exist()
    {
        var redis = server.RedisOfItsOwn;
        await using var stage = await WorkerStage.StartAsync(server, "payzo_no_such_mailbox", isWorking: false, redis);
        await stage.StartWorkerAsync(redis, ("Email:MostCodesADayToAddress", "1"));
        var (one, other, address) = (await SignUpAsync(stage), await SignUpAsync(stage), WorkerStage.NewAddress());
        stage.Mail.Answers = (command, _) => command == "RCPT" ? "550 5.1.1 No such mailbox" : null;

        await WorkerStage.AddEmailAsync(one, address);
        await stage.CodesAreHandledAsync();
        await WorkerStage.AddEmailAsync(other, address);

        await WorkerStage.UntilCodeIsAsync(one, "refused");
        await WorkerStage.UntilCodeIsAsync(other, "refused");
    }

    /// <summary>What is wrong with our own account concerns every email, and somebody repairs it. So nothing is lost meanwhile.</summary>
    [Theory]
    [InlineData("payzo_wrong_mail_password", "AUTH", "535 5.7.8 Wrong password")]
    [InlineData("payzo_unknown_sender", "MAIL", "550 5.7.1 The domain isn't verified")]
    [InlineData("payzo_full_mailbox", "RCPT", "452 4.2.2 Mailbox full")]
    public async Task What_somebody_can_repair_is_tried_again(string name, string at, string answer)
    {
        await using var stage = await WorkerStage.StartAsync(server, name);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var address = await stage.GetReceiptsAsync(recipient.Browser);

        var tries = 0;
        stage.Mail.Answers = (command, _) => command == at && Interlocked.Increment(ref tries) > 0 ? answer : null;
        await stage.PayAsync(payer, recipient, 100);
        await stage.UntilLaterAsync(() => tries >= 5, () => $"There were only {tries} tries.");
        stage.Mail.Answers = null;
        await stage.UntilLaterAsync(() => stage.Mail.To(address).Length == 2, () => "The receipt didn't come.");
        Assert.True((await WorkerStage.EmailsOfAsync(recipient.Browser)).Email.GetProperty("takesMail").GetBoolean());
    }

    /// <summary>Whoever stands between us and the provider must not get to read a code or a receipt, and not the password either.</summary>
    [Fact]
    public async Task Without_encryption_and_the_right_certificate_nothing_is_sent()
    {
        var mail = new PretendMailServer(encryptsFromTheStart: false); // the stage ends it
        await using var stage = await WorkerStage.StartAsync(server, "payzo_mail_in_the_open", mail);
        var (one, other) = (await SignUpAsync(stage), await SignUpAsync(stage));

        mail.IsOverheard = true;
        var address = WorkerStage.NewAddress();
        await WorkerStage.AddEmailAsync(one, address);
        await WorkerStage.UntilAsync(() => Task.FromResult(stage.Failed > 0), () => Task.FromResult("Nobody has tried."));
        Assert.All(mail.Said, line => Assert.StartsWith("EHLO", line, StringComparison.Ordinal));
        mail.IsOverheard = false;
        stage.Clock.Advance(TimeSpan.FromMinutes(1));
        await stage.MailAsync(address);

        // A worker that knows only the certificates that everybody knows.
        await stage.StopWorkerAsync();
        var before = mail.Said.Length;
        await stage.StartWorkerWithoutTrustAsync();
        await WorkerStage.AddEmailAsync(other, WorkerStage.NewAddress());
        await WorkerStage.UntilAsync(
            () => Task.FromResult(stage.Log.All.Any(line => line.Contains("Couldn't send message", StringComparison.Ordinal) && line.Contains("SslHandshakeException", StringComparison.Ordinal))),
            () => Task.FromResult($"The certificate wasn't refused. {string.Join('\n', stage.Log.All)}"));
        Assert.All(mail.Said[before..], line => Assert.True(line.StartsWith("EHLO", StringComparison.Ordinal) || line == "STARTTLS", line));
    }

    /// <summary>A free plan ends at 100 emails a day. People go on paying, the operator hears of it, and codes still work for a while.</summary>
    [Fact]
    public async Task When_the_emails_of_a_day_are_used_up_the_rest_is_dropped_and_somebody_hears_of_it()
    {
        var redis = server.RedisOfItsOwn;
        await using var stage = await WorkerStage.StartAsync(server, "payzo_too_many_emails", isWorking: false, redis);
        await stage.StartWorkerAsync(redis, ("Email:MostADay", "5"), ("Email:KeptForCodes", "2"), ("Email:MostCodesADayToAddress", "1"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        using var metrics = new EventMetrics(stage.Worker.Services);
        var address = await stage.GetReceiptsAsync(recipient.Browser); // 1

        foreach (var amount in (long[])[100, 200, 300, 400]) // 2 and 3
        {
            await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, amount));
        }

        Assert.Equal(3, stage.Mail.To(address).Length);
        await stage.GetReceiptsAsync(payer.Browser); // 4
        await stage.GetReceiptsAsync(await SignUpAsync(stage)); // 5
        var (unlucky, curious) = (await SignUpAsync(stage), await SignUpAsync(stage));
        await WorkerStage.AddEmailAsync(unlucky, WorkerStage.NewAddress());
        await WorkerStage.AddEmailAsync(curious, address); // it has got all codes of its day, and nobody may notice the difference
        await WorkerStage.UntilCodeIsAsync(unlucky, "notSent");
        await WorkerStage.UntilCodeIsAsync(curious, "notSent");
        Assert.Equal(5, stage.Mail.All.Length);
        Assert.Equal(4, metrics.Read("payzo.emails.paused"));
        Assert.Single(stage.Log.All, line => line.StartsWith("No more receipts go out by email until tomorrow", StringComparison.Ordinal));
        Assert.Single(stage.Log.All, line => line.StartsWith("No more emails go out until tomorrow", StringComparison.Ordinal));

        // The next day has its own, and those of today don't come any more.
        stage.Clock.Advance(TimeSpan.FromDays(1));
        await stage.IsHandledAsync(await stage.PayAsync(payer, recipient, 500));
        await stage.MailAsync(address, 4);
        Assert.Contains("\u20665\u2069", stage.Mail.To(address)[3].Subject, StringComparison.Ordinal);
    }

    /// <summary>Otherwise one busy shop would take the emails of everybody.</summary>
    [Fact]
    public async Task One_person_gets_only_so_many_receipts_a_day()
    {
        var redis = server.RedisOfItsOwn;
        await using var stage = await WorkerStage.StartAsync(server, "payzo_busy_shop", isWorking: false, redis);
        await stage.StartWorkerAsync(redis, ("Email:MostReceiptsADay", "2"));
        var (payer, busy) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (address, other) = (await stage.GetReceiptsAsync(busy.Browser), await stage.GetReceiptsAsync(payer.Browser));

        for (var amount = 100; amount <= 300; amount += 100)
        {
            await stage.IsHandledAsync(await stage.PayAsync(payer, busy, amount));
        }

        Assert.Equal((3, 3), (stage.Mail.To(address).Length, stage.Mail.To(other).Length));
        Assert.DoesNotContain(stage.Log.All, line => line.StartsWith("No more", StringComparison.Ordinal)); // nobody has to do anything about it
    }

    /// <summary>After ten minutes the person has gone, or has asked again. A code that comes hours later would only be a riddle.</summary>
    [Fact]
    public async Task A_code_that_cannot_be_sent_for_ten_minutes_is_given_up()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_late_code");
        var browser = await SignUpAsync(stage);
        var address = WorkerStage.NewAddress();
        stage.Mail.Answers = (_, _) => "421 4.3.2 Not now";
        await WorkerStage.AddEmailAsync(browser, address);
        await WorkerStage.UntilAsync(() => Task.FromResult(stage.Failed > 0), () => Task.FromResult("Nobody has tried."));
        Assert.Equal("onItsWay", (await WorkerStage.EmailsOfAsync(browser)).New.GetProperty("code").GetString());

        stage.Mail.Answers = null;
        stage.Clock.Advance(TimeSpan.FromMinutes(11));
        await WorkerStage.UntilCodeIsAsync(browser, "notSent");
        await stage.CodesAreHandledAsync();
        Assert.Empty(stage.Mail.To(address));
    }

    /// <summary>
    /// Nobody has shown that they read there. So Payzo forgets such an address after a day, whoever it belongs to, and the worker that does it
    /// can't even see it.
    /// </summary>
    [Fact]
    public async Task An_address_that_nobody_confirms_is_forgotten_after_a_day()
    {
        await using var stage = await WorkerStage.StartAsync(server, "payzo_unconfirmed");
        var (old, younger, confirmed) = (await SignUpAsync(stage), await SignUpAsync(stage), await SignUpAsync(stage));
        await WorkerStage.AddEmailAsync(old, WorkerStage.NewAddress());
        await WorkerStage.AddEmailAsync(younger, WorkerStage.NewAddress());
        var address = await stage.GetReceiptsAsync(confirmed);
        await stage.CodesAreHandledAsync();
        await stage.AskAsync(
            """
            update notifications.new_emails set asked_at = asked_at - case when customer_id = (select customer_id from notifications.new_emails order by asked_at limit 1)
              then interval '24 hours 1 minute' else interval '23 hours' end
            """);

        await stage.StopWorkerAsync();
        await stage.StartWorkerAsync(); // it looks when it starts, and then every hour

        await WorkerStage.UntilAsync(
            async () => (await WorkerStage.EmailsOfAsync(old)).New.ValueKind == JsonValueKind.Null, () => Task.FromResult("The old one is still there."));
        Assert.Equal("1", await stage.AskAsync("select count(*) from notifications.new_emails"));
        Assert.Equal(JsonValueKind.Object, (await WorkerStage.EmailsOfAsync(younger)).New.ValueKind);
        Assert.Equal(address, (await WorkerStage.EmailsOfAsync(confirmed)).Email.GetProperty("address").GetString());
    }

    private static async Task<Browser> SignUpAsync(WorkerStage stage)
    {
        var browser = new Browser(stage.Server.Http);
        await browser.SignUpWithNewNumberAsync();
        return browser;
    }
}
