using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Notifications;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Notifications;

/// <summary>One Payzo with a worker for all tests of <see cref="NotificationTests"/>, because starting one takes some seconds.</summary>
public sealed class NotificationStage(PayzoServer server) : IAsyncLifetime
{
    internal WorkerStage Stage { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Stage = await WorkerStage.StartAsync(server, "payzo_notifications");

    public ValueTask DisposeAsync() => Stage.DisposeAsync();
}

/// <summary>What people read on their phones when money moves, and who doesn't read it.</summary>
public sealed class NotificationTests(PayzoServer server, NotificationStage shared) : IClassFixture<NotificationStage>
{
    private readonly WorkerStage _stage = shared.Stage;

    [Fact]
    public async Task Money_that_arrives_is_on_the_phone_of_whoever_gets_it()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var phoneOfPayer = await _stage.SwitchOnAsync(payer);

        var watch = Stopwatch.StartNew();
        var payment = await _stage.PayAsync(payer, recipient, 125_050, "اتصل بالرقم 0999");
        var got = Assert.Single(await WorkerStage.GotAsync(phone));

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(30)); // on a busy computer. Usually it is one or two
        Assert.Equal("أموال تجريبية: وصلتك \u20661,250.50\u2069 ليرة", got.Title);
        Assert.Equal($"من \u2068{payer.Name}\u2069. المال في حسابك.", got.Body);
        Assert.Equal(8030, JsonElement.Parse(got.Json).GetProperty("web_push").GetInt32());
        Assert.Equal(("ar", "rtl", $"https://payzo.example/activity/{payment}", $"payment-{payment}"), (TextIn(got, "lang"), TextIn(got, "dir"), TextIn(got, "navigate"), TextIn(got, "tag")));

        // As RFC 8030 and 8292 want it.
        Assert.Equal(("86400", $"{payment:N}", "high"), (got.Ttl, got.Topic, got.Urgency));
        Assert.Equal((got.Audience, "https://payzo.example"), (got.Token.GetProperty("aud").GetString(), got.Token.GetProperty("sub").GetString()));
        Assert.InRange(DateTimeOffset.FromUnixTimeSeconds(got.Token.GetProperty("exp").GetInt64()) - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));

        // Others can read it on a locked screen. The note is somebody else's text, and must not look like ours.
        Assert.Equal("title body lang dir tag navigate", string.Join(' ', got.Notification.EnumerateObject().Select(field => field.Name)));
        foreach (var secret in (string[])["0999", payer.AccountNumber[^4..], recipient.AccountNumber[^4..], payer.Phone[4..], recipient.Phone[4..], "الياسمين", "250,000"])
        {
            Assert.DoesNotContain(secret, $"{got.Title} {got.Body}", StringComparison.Ordinal);
        }

        await _stage.IsHandledAsync(payment);
        Assert.Empty(phoneOfPayer.Got); // they are looking at the app
    }

    /// <summary>With the real bank and the server that sends payments to it, and nobody who helps.</summary>
    [Fact]
    public async Task All_of_it_works_together()
    {
        var database = new Npgsql.NpgsqlConnectionStringBuilder(server.AppDatabase) { Database = _stage.Name }.ConnectionString;
        await using var carrying = server.StartCarrying(("ConnectionStrings:Payzo", database), settings: ("Events:Prefix", _stage.Name));
        var (payer, recipient, phone) = await _stage.NewPairAsync();

        var payment = await (payer with { Browser = payer.Browser.Copy(carrying.Http) }).PayAsync(recipient, 50_000);

        Assert.Equal($"https://payzo.example/activity/{payment}", TextIn(Assert.Single(await WorkerStage.GotAsync(phone)), "navigate"));
    }

    [Fact]
    public async Task Somebody_who_reads_English_gets_it_in_English()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        await _stage.SwitchOnAsync(recipient, "en", phone);

        await _stage.PayAsync(payer, recipient, 150_000);
        var got = Assert.Single(await WorkerStage.GotAsync(phone));

        Assert.Equal(("Test money: You got \u20661,500\u2069 lira", $"From \u2068{payer.Name}\u2069. The money is in your account."), (got.Title, got.Body));
        Assert.Equal(("en", "ltr"), (TextIn(got, "lang"), TextIn(got, "dir")));
        Assert.Equal("en", await LanguageAsync()); // so that the app can tell whether its own has got through

        // They switch the app back to Arabic.
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.SendAsync(HttpMethod.Put, "/notifications/language", new { language = "ar" })).Status);
        await _stage.PayAsync(payer, recipient, 160_000);
        Assert.Equal("ar", TextIn((await WorkerStage.GotAsync(phone, 2))[1], "lang"));
        Assert.Equal("ar", await LanguageAsync());

        async Task<string?> LanguageAsync() => (await recipient.Browser.GetAsync("/notifications")).Body.GetProperty("language").GetString();
    }

    /// <summary>"You got it" is only for money that has arrived.</summary>
    [Fact]
    public async Task Money_that_is_on_its_way_is_not_called_received_before_it_is_there()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();

        var payment = await _stage.PayAsync(payer, recipient, 300_000, steps: PaymentState.Settled);
        var first = Assert.Single(await WorkerStage.GotAsync(phone));
        await _stage.StepAsync(payment, PaymentState.Completed);
        var second = (await WorkerStage.GotAsync(phone, 2))[1];

        Assert.Equal(("أموال تجريبية: \u20663,000\u2069 ليرة في الطريق إليك", $"من \u2068{payer.Name}\u2069. بنكك يضيفها الآن."), (first.Title, first.Body));
        Assert.Equal("أموال تجريبية: وصلتك \u20663,000\u2069 ليرة", second.Title);
        Assert.Equal((TextIn(first, "tag"), first.Topic), (TextIn(second, "tag"), second.Topic)); // so it takes the place of the first one
    }

    [Fact]
    public async Task When_a_payment_comes_back_the_payer_hears_of_it_and_so_does_whoever_was_waiting_for_it()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var phoneOfPayer = await _stage.SwitchOnAsync(payer);

        await _stage.PayAsync(payer, recipient, 700, steps: [PaymentState.Settled, PaymentState.Returned]);
        var back = Assert.Single(await WorkerStage.GotAsync(phoneOfPayer));
        var never = await UntilTitleAsync(phone, "إلى المرسل");

        Assert.Equal(("أموال تجريبية: عادت إليك \u20667\u2069 ليرات", $"كنت قد أرسلتها إلى \u2068{recipient.Name}\u2069، والمبلغ كله في حسابك من جديد."), (back.Title, back.Body));
        Assert.Equal(("أموال تجريبية: عادت إلى المرسل \u20667\u2069 ليرات", $"المال عند \u2068{payer.Name}\u2069 من جديد."), (never.Title, never.Body));
    }

    /// <summary>
    /// The payment stays "completed", so its state says nothing. Each part that comes back is a piece of news of its own, with what moved now and out of how
    /// much. Each of the two hears of it once their own bank has said so, and nobody reads anything about the other one's.
    /// </summary>
    [Fact]
    public async Task Each_part_that_comes_back_after_the_end_is_told_once_to_both_people()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var phoneOfPayer = await _stage.SwitchOnAsync(payer);
        var payment = await _stage.PayAsync(payer, recipient, 75_000);
        await WorkerStage.GotAsync(phone);

        await _stage.GoesBackAsync(payment, 30_000, sides: PaymentSide.Payer);
        var first = Assert.Single(await WorkerStage.GotAsync(phoneOfPayer));
        await _stage.IsBackHandledAsync(payment);
        Assert.Single(phone.Got); // so far only that it had arrived
        await _stage.GoesBackAsync(payment, 30_000, sides: PaymentSide.Recipient);
        var firstThere = (await WorkerStage.GotAsync(phone, 2))[1];
        await _stage.GoesBackAsync(payment, 10_050);
        var (second, secondThere) = ((await WorkerStage.GotAsync(phoneOfPayer, 2))[1], (await WorkerStage.GotAsync(phone, 3))[2]);

        Assert.Equal(("أموال تجريبية: عادت إليك \u2066300\u2069 ليرة", $"كنت قد أرسلت \u2066750\u2069 ليرة إلى \u2068{recipient.Name}\u2069. هذا جزء منها، وهو في حسابك من جديد."), (first.Title, first.Body));
        Assert.Equal(("أموال تجريبية: عادت \u2066300\u2069 ليرة من حسابك إلى المرسل", $"كانت قد وصلتك \u2066750\u2069 ليرة من \u2068{payer.Name}\u2069، وهذا جزء منها."), (firstThere.Title, firstThere.Body));
        Assert.Equal(("أموال تجريبية: عادت إليك \u2066100.50\u2069 ليرة", first.Body), (second.Title, second.Body));
        Assert.Equal(("أموال تجريبية: عادت \u2066100.50\u2069 ليرة من حسابك إلى المرسل", firstThere.Body), (secondThere.Title, secondThere.Body));

        // None takes the place of another, neither on the phone nor while it is off, and each leads to the payment.
        Pushed[] all = [phone.Got[0], first, firstThere, second, secondThere];
        Assert.Equal((5, 5), (all.Select(one => TextIn(one, "tag")).Distinct().Count(), all.Select(one => one.Topic).Distinct().Count()));
        Assert.All(all, one => Assert.Equal($"https://payzo.example/activity/{payment}", TextIn(one, "navigate")));

        // The same events once more, as after Kafka has lost them.
        await _stage.IsBackHandledAsync(payment, 4);
        await _stage.AskAsync(
            $"""
            insert into events.published ("Id", "Version", "Name", "Content", "Retries", "Added", "StatusName")
            select "Id" + (1::bigint << 40), "Version", "Name", "Content", 0, "Added", 'Scheduled' from events.published where "Name" like '%payments.money-back' and "Content" like '%{payment}%'
            """);
        await _stage.IsBackHandledAsync(payment, 8);
        Assert.Equal((2, 3), (phoneOfPayer.Got.Length, phone.Got.Length));
    }

    /// <summary>
    /// Somebody typed the number of an account (#38). If its owner isn't on Payzo, there is nobody to tell, and the payer hears what concerns them all the
    /// same. If the owner is, they hear of their money like everybody else.
    /// </summary>
    [Fact]
    public async Task Of_money_for_a_typed_account_only_its_owner_hears_if_they_are_on_Payzo()
    {
        var (payer, account) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync("cloud"));
        var (phoneOfPayer, phone) = (await _stage.SwitchOnAsync(payer), await _stage.SwitchOnAsync(account));
        var payment = await payer.PayAsync(account, 75_000);
        var owner = Guid.Parse(await _stage.AskAsync($"select recipient_id from payments.payments where id = '{payment}'"));
        await _stage.TypeAccountAsync(payment);

        await _stage.StepAsync(payment, PaymentState.Completed);
        await _stage.IsHandledAsync(payment);
        await _stage.GoesBackAsync(payment, 30_000);
        await _stage.IsBackHandledAsync(payment);

        Assert.Equal($"https://payzo.example/activity/{payment}", TextIn(Assert.Single(await WorkerStage.GotAsync(phoneOfPayer)), "navigate"));
        Assert.Empty(phone.Got);

        var theirs = await payer.PayAsync(account, 50_000);
        await _stage.TypeAccountAsync(theirs, owner);
        await _stage.StepAsync(theirs, PaymentState.Completed);

        Assert.Equal($"https://payzo.example/activity/{theirs}", TextIn(Assert.Single(await WorkerStage.GotAsync(phone)), "navigate"));
    }

    /// <summary>The bank of a typed account told no name. While this release still runs, the end of the number stands in its place, on the phone and in the email.</summary>
    [Fact]
    public async Task Where_a_bank_told_no_name_people_are_told_the_end_of_the_number()
    {
        var (payer, account) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync("cloud"));
        var (phone, address) = (await _stage.SwitchOnAsync(payer), await _stage.GetReceiptsAsync(payer.Browser));
        var payment = await payer.PayAsync(account, 75_000);
        await _stage.TypeAccountAsync(payment, isNamed: false);

        await _stage.StepAsync(payment, PaymentState.Completed);
        var receipt = (await _stage.MailAsync(address, 2))[1];
        await _stage.GoesBackAsync(payment, 30_000);
        var back = Assert.Single(await WorkerStage.GotAsync(phone));

        var end = $"•••• {account.AccountNumber[^4..]}";
        Assert.Contains(end, receipt.Text, StringComparison.Ordinal);
        Assert.Equal($"كنت قد أرسلت \u2066750\u2069 ليرة إلى \u2068{end}\u2069. هذا جزء منها، وهو في حسابك من جديد.", back.Body);
    }

    /// <summary>Money that comes back belongs to "money comes back", and money that leaves again to "money arrives", as when a whole payment comes back.</summary>
    [Fact]
    public async Task What_comes_back_after_the_end_follows_the_same_choices()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var phoneOfPayer = await _stage.SwitchOnAsync(payer);
        await _stage.SwitchOnAsync(payer, "en", phoneOfPayer);
        await ChooseAsync(payer, received: false, returned: true);
        await ChooseAsync(recipient, received: false, returned: true);
        var payment = await _stage.PayAsync(payer, recipient, 1_000);
        await _stage.GoesBackAsync(payment, 1_000);
        await _stage.IsBackHandledAsync(payment, 2);
        var back = Assert.Single(phoneOfPayer.Got);
        Assert.Equal(("Test money: \u206610\u2069 lira came back to you", $"You had sent it to \u2068{recipient.Name}\u2069. All of it is in your account again."), (back.Title, back.Body));
        Assert.Empty(phone.Got);

        await ChooseAsync(payer, received: true, returned: false);
        await ChooseAsync(recipient, received: true, returned: false);
        await _stage.SwitchOnAsync(recipient, "en", phone);
        var other = await _stage.PayAsync(payer, recipient, 2_000);
        await WorkerStage.GotAsync(phone);
        await _stage.GoesBackAsync(other, 500);
        await _stage.IsBackHandledAsync(other, 2);
        Assert.Single(phoneOfPayer.Got);
        Assert.Equal(
            ("Test money: \u20665\u2069 lira left your account again", $"You had got \u206620\u2069 lira from \u2068{payer.Name}\u2069. This part of it went back to the sender."),
            (phone.Got[1].Title, phone.Got[1].Body));
    }

    [Fact]
    public async Task Each_kind_can_be_switched_off()
    {
        var (one, other) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        var phone = await _stage.SwitchOnAsync(one);
        Assert.Equal((true, true, true), await ChoicesAsync(one));

        await ChooseAsync(one, received: false, returned: true);
        await _stage.IsHandledAsync(await _stage.PayAsync(other, one, 100));
        Assert.Empty(phone.Got);
        await _stage.PayAsync(one, other, 200, steps: PaymentState.Returned);
        Assert.Contains("عادت إليك", (await WorkerStage.GotAsync(phone))[0].Title, StringComparison.Ordinal);

        await ChooseAsync(one, received: true, returned: false);
        await _stage.IsHandledAsync(await _stage.PayAsync(one, other, 300, steps: PaymentState.Returned), PaymentState.Returned);
        await _stage.PayAsync(other, one, 400);
        Assert.Contains("وصلتك", (await WorkerStage.GotAsync(phone, 2))[1].Title, StringComparison.Ordinal);
        Assert.Equal((true, false, true), await ChoicesAsync(one));

        static async Task<(bool, bool, bool)> ChoicesAsync(Person person)
        {
            var answer = await person.Browser.GetAsync("/notifications");
            return (answer.Body.GetProperty("moneyReceived").GetBoolean(), answer.Body.GetProperty("moneyReturned").GetBoolean(), answer.Body.GetProperty("isOnHere").GetBoolean());
        }
    }

    [Fact]
    public async Task It_goes_to_every_phone_of_the_person_and_to_none_that_was_switched_off()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var second = recipient with { Browser = await SignInOnNewPhoneAsync(recipient) };
        var (other, off) = (await _stage.SwitchOnAsync(second), await _stage.SwitchOnAsync(recipient with { Browser = await SignInOnNewPhoneAsync(recipient) }));
        var third = recipient with { Browser = await SignInOnNewPhoneAsync(recipient) };
        await _stage.SwitchOnAsync(third, phone: off); // the same browser, after signing in once more
        Assert.Equal(HttpStatusCode.NoContent, (await third.Browser.SendAsync(HttpMethod.Delete, "/notifications/phone")).Status);

        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 100));

        Assert.Equal((1, 1, 0), (phone.Got.Length, other.Got.Length, off.Got.Length));
        Assert.False((await third.Browser.GetAsync("/notifications")).Body.GetProperty("isOnHere").GetBoolean());
    }

    [Fact]
    public async Task Nothing_goes_to_a_phone_after_signing_out_there()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var id = await _stage.AskAsync("select id from notifications.phones order by added_at desc limit 1");

        Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.SignOutAsync()).Status);
        Assert.Equal("0", await _stage.AskAsync($"select (select count(*) from notifications.phones where id = '{id}') + (select count(*) from notifications.phone_addresses where phone_id = '{id}')"));
        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 100));

        Assert.Equal(0, phone.Tries);
    }

    /// <summary>Sending takes a moment, and a person can sign out in just that one.</summary>
    [Fact]
    public async Task Nothing_goes_to_a_phone_after_signing_out_while_another_phone_gets_its_message()
    {
        var (payer, recipient, one) = await _stage.NewPairAsync();
        var elsewhere = recipient with { Browser = await SignInOnNewPhoneAsync(recipient) };
        var other = await _stage.SwitchOnAsync(elsewhere);
        var isFirst = new TaskCompletionSource<PretendPhone>(TaskCreationOptions.RunContinuationsAsynchronously);
        var goesOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        foreach (var phone in (PretendPhone[])[one, other])
        {
            phone.Waits = async () =>
            {
                isFirst.TrySetResult(phone);
                await goesOn.Task;
            };
        }

        var payment = await _stage.PayAsync(payer, recipient, 100);
        var first = await isFirst.Task.WaitAsync(TimeSpan.FromSeconds(45), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, (await (first == one ? elsewhere : recipient).Browser.SignOutAsync()).Status);
        goesOn.SetResult();
        await _stage.IsHandledAsync(payment);

        Assert.Equal((1, 0), (first.Got.Length, (first == one ? other : one).Got.Length));
    }

    /// <summary>A session also ends without anybody's signing out there. Then no server tells the worker, which has to look by itself.</summary>
    [Theory]
    [InlineData("delete from accounts.sessions where id = '{0}'")]
    [InlineData("update accounts.sessions set last_used_at = now() - interval '91 days' where id = '{0}'")]
    [InlineData("update accounts.sessions set signed_in_at = now() - interval '91 days' where id = '{0}'")]
    public async Task Nothing_goes_to_a_phone_whose_session_is_over(string end)
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var id = await _stage.AskAsync("select id from notifications.phones order by added_at desc limit 1");

        await _stage.AskAsync(end.Replace("{0}", id, StringComparison.Ordinal));
        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 100));

        Assert.Equal(0, phone.Tries);
        Assert.Equal("0", await _stage.AskAsync($"select count(*) from notifications.phones where id = '{id}'"));
    }

    /// <summary>Whoever signed in last has the phone, also if the one before never signed out and the new one gets no notifications.</summary>
    [Fact]
    public async Task Nothing_goes_to_a_phone_on_which_somebody_else_has_signed_in()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        Assert.Equal("choosePin", (await recipient.Browser.ProveAsync(Browser.NewNumber())).Step);
        Assert.Equal(HttpStatusCode.OK, (await recipient.Browser.SignUpAsync()).Status); // in the same browser

        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 100));

        Assert.Equal(0, phone.Tries);
    }

    /// <summary>The same browser has the same address for everybody who uses it. If the first cookie was lost, only the address says so.</summary>
    [Fact]
    public async Task An_address_belongs_to_whoever_switched_notifications_on_there_last()
    {
        var (payer, first, phone) = await _stage.NewPairAsync();
        var second = await _stage.NewPersonAsync();
        await _stage.SwitchOnAsync(second, phone: phone);

        await _stage.IsHandledAsync(await _stage.PayAsync(payer, first, 100));
        Assert.Equal(0, phone.Tries);
        await _stage.PayAsync(payer, second, 200);

        Assert.Contains("\u20662\u2069", Assert.Single(await WorkerStage.GotAsync(phone)).Title, StringComparison.Ordinal);
        Assert.False((await first.Browser.GetAsync("/notifications")).Body.GetProperty("isOnHere").GetBoolean());
    }

    [Theory]
    [InlineData(StatusCodes.Status410Gone)]
    [InlineData(StatusCodes.Status404NotFound)]
    public async Task A_phone_that_is_gone_is_forgotten(int status)
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        phone.Answers = response => response.StatusCode = status;

        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 100));
        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 200));

        Assert.Equal(1, phone.Tries);
        Assert.False((await recipient.Browser.GetAsync("/notifications")).Body.GetProperty("isOnHere").GetBoolean());
    }

    /// <summary>Google and Apple can each be down for themselves. Whoever has got it doesn't get it again.</summary>
    [Fact]
    public async Task What_could_not_be_sent_is_tried_again_and_nothing_comes_twice()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var broken = await _stage.SwitchOnAsync(recipient with { Browser = await SignInOnNewPhoneAsync(recipient) }, phone: _stage.Push.NewPhone("web.push.apple.com"));
        broken.Answers = response =>
        {
            response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            response.Headers.RetryAfter = "600";
        };

        var payment = await _stage.PayAsync(payer, recipient, 100);
        await WorkerStage.GotAsync(phone);
        await WorkerStage.UntilAsync(() => Task.FromResult(broken.Tries > 0), () => Task.FromResult("Nobody has tried."));
        await _stage.UntilTriedAsync(payment, 5); // the event has come again some times, and Apple wants to be left alone
        Assert.Equal(1, broken.Tries);
        using (var metrics = new EventMetrics(_stage.Worker.Services))
        {
            await WorkerStage.UntilAsync(() => Task.FromResult(metrics.Read("payzo.events.untold") > 0), () => Task.FromResult("Nobody says that somebody still has to be told."));
        }

        broken.Answers = null;
        _stage.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Single(await WorkerStage.GotAsync(broken));
        await _stage.IsHandledAsync(payment);
        Assert.Equal((1, 1), (phone.Got.Length, broken.Got.Length));

        // The log says that something was wrong, and nothing about whose phone it is.
        Assert.Contains(_stage.Log.All, line => line.Contains("Couldn't send message", StringComparison.Ordinal) && line.Contains("503", StringComparison.Ordinal));
        Assert.DoesNotContain(_stage.Log.All, line => line.Contains("executing the subscription method", StringComparison.Ordinal)); // CAP, once a minute
        Assert.DoesNotContain(_stage.Log.All, line => line.Contains(broken.Path, StringComparison.Ordinal) || line.Contains(payer.Name, StringComparison.Ordinal));
    }

    /// <summary>The person's browser says where its notifications go, and so could somebody who wants our server to call another one.</summary>
    [Theory]
    [InlineData("https://10.0.0.5/fcm/send/abc")]
    [InlineData("https://localhost/fcm/send/abc")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://[::1]/fcm/send/abc")]
    [InlineData("https://evil.example/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com.evil.example/fcm/send/abc")]
    [InlineData("https://evilfcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://googleapis.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com@evil.example/fcm/send/abc")]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("file:///etc/passwd")]
    [InlineData("fcm/send/abc")]
    public async Task Payzo_sends_nothing_to_an_address_that_is_no_push_service(string address)
    {
        var browser = new Browser(_stage.Server.Http);
        await browser.SignUpWithNewNumberAsync();
        var subscription = JsonSerializer.SerializeToNode(_stage.Push.NewPhone().Subscription)!;
        subscription["endpoint"] = address;

        var answer = await browser.SendAsync(HttpMethod.Put, "/notifications/phone", new { pushKey = await KeyAsync(browser), subscription });

        Assert.Equal((HttpStatusCode.BadRequest, "unknown-push-service"), (answer.Status, answer.Problem));
        Assert.False((await browser.GetAsync("/notifications")).Body.GetProperty("isOnHere").GetBoolean());
    }

    [Theory]
    [InlineData("web.push.apple.com")]
    [InlineData("updates.push.services.mozilla.com")]
    [InlineData("wns2-par02p.notify.windows.com")]
    public async Task The_push_services_of_all_browsers_are_known(string host)
    {
        var (payer, recipient) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        var phone = await _stage.SwitchOnAsync(recipient, phone: _stage.Push.NewPhone(host));

        await _stage.PayAsync(payer, recipient, 100);

        Assert.Equal($"https://{host}", Assert.Single(await WorkerStage.GotAsync(phone)).Audience);
    }

    /// <summary>A service that was taken over could name another address, and we would send a request there.</summary>
    [Fact]
    public async Task Nobody_can_send_Payzo_on_to_another_address()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        phone.Answers = response =>
        {
            response.StatusCode = StatusCodes.Status307TemporaryRedirect;
            response.Headers.Location = "https://10.0.0.5/inside";
        };

        await _stage.PayAsync(payer, recipient, 100);
        await WorkerStage.UntilAsync(() => Task.FromResult(phone.Tries > 0), () => Task.FromResult("Nobody has tried."));
        await WorkerStage.UntilAsync(
            () => Task.FromResult(_stage.Log.All.Any(line => line.Contains("Couldn't send message", StringComparison.Ordinal) && line.Contains("307", StringComparison.Ordinal))),
            () => Task.FromResult("The answer wasn't refused."));

        Assert.DoesNotContain("10.0.0.5", _stage.Push.Connections);
        phone.Answers = null;
        _stage.Clock.Advance(TimeSpan.FromHours(2));
    }

    [Fact]
    public async Task Keys_that_are_none_and_an_old_key_of_ours_are_refused()
    {
        var browser = new Browser(_stage.Server.Http);
        await browser.SignUpWithNewNumberAsync();
        using var phone = new PretendPhone("fcm.googleapis.com");
        var key = await KeyAsync(browser);
        var good = JsonSerializer.SerializeToNode(phone.Subscription)!;

        foreach (var (name, value) in ((string, string)[])[("p256dh", "BCVx"), ("p256dh", new string('A', 87)), ("auth", "AAAA"), ("auth", "not base64!")])
        {
            var bad = good.DeepClone();
            bad["keys"]![name] = value;
            Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Put, "/notifications/phone", new { pushKey = key, subscription = bad })).Status);
        }

        var old = await browser.SendAsync(HttpMethod.Put, "/notifications/phone", new { pushKey = "BP4z9KsN6nGRTbVYI", subscription = good });
        Assert.Equal((HttpStatusCode.Conflict, "push-key-changed"), (old.Status, old.Problem));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(HttpMethod.Put, "/notifications/phone", new { pushKey = key, subscription = good })).Status);
    }

    /// <summary>Whoever has the address of a phone can recognise it elsewhere, so nobody finds it in the database, and not in a trace either.</summary>
    [Fact]
    public async Task The_address_of_a_phone_is_a_secret()
    {
        var addresses = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name != "Microsoft.AspNetCore", // that is also the push service itself, which knows the address
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => addresses.Enqueue($"{activity.DisplayName} {string.Join(' ', activity.TagObjects.Select(tag => tag.Value))}"),
        };
        ActivitySource.AddActivityListener(listener);
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        await _stage.PayAsync(payer, recipient, 100);
        await WorkerStage.GotAsync(phone);

        Assert.NotEmpty(addresses);
        Assert.DoesNotContain(addresses, line => line.Contains(phone.Path, StringComparison.Ordinal));
        var kept = await _stage.AskAsync("select string_agg(concat_ws(' ', p, a), ' ') from notifications.phones p, notifications.phone_addresses a");
        Assert.NotEmpty(kept);
        Assert.DoesNotContain(phone.Path, kept, StringComparison.Ordinal);
        Assert.DoesNotContain("googleapis", kept, StringComparison.Ordinal);
    }

    /// <summary>Otherwise somebody could sign in again and again and let us send thousands of notifications for each payment.</summary>
    [Fact]
    public async Task Only_the_ten_newest_phones_of_a_person_get_notifications()
    {
        var recipient = await _stage.NewPersonAsync();
        var customer = await _stage.AskAsync("select customer_id from accounts.sessions order by signed_in_at desc limit 1");
        // Eleven older ones. Signing in that often would take the codes of two days.
        await _stage.AskAsync(
            $"""
            insert into notifications.phones (id, customer_id, address_hash, subscription, made_for, added_at)
            select gen_random_uuid(), '{customer}', 'hash-' || n, 'x', 'x', now() - n * interval '1 hour' from generate_series(1, 11) n
            """);

        await _stage.SwitchOnAsync(recipient);

        Assert.Equal("10 8", await _stage.AskAsync(
            $"select concat_ws(' ', count(*), count(*) filter (where added_at > now() - interval '9 hours' and address_hash like 'hash-%')) from notifications.phones where customer_id = '{customer}'"));
    }

    private static async Task ChooseAsync(Person person, bool received, bool returned) =>
        Assert.Equal(HttpStatusCode.NoContent, (await person.Browser.SendAsync(HttpMethod.Put, "/notifications", new { moneyReceived = received, moneyReturned = returned })).Status);

    private static string? TextIn(Pushed pushed, string field) => pushed.Notification.GetProperty(field).GetString();

    private static async Task<string?> KeyAsync(Browser browser) => (await browser.GetAsync("/notifications")).Body.GetProperty("pushKey").GetString();

    private static async Task<Pushed> UntilTitleAsync(PretendPhone phone, string words)
    {
        await WorkerStage.UntilAsync(
            () => Task.FromResult(phone.Got.Any(got => got.Title.Contains(words, StringComparison.Ordinal))),
            () => Task.FromResult($"The phone got only {string.Join(", ", phone.Got.Select(got => got.Title))}."));
        return phone.Got.First(got => got.Title.Contains(words, StringComparison.Ordinal));
    }

    private async Task<Browser> SignInOnNewPhoneAsync(Person person)
    {
        var browser = new Browser(_stage.Server.Http);
        Assert.Equal("verifyPin", (await browser.ProveAsync(person.Phone)).Step);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SignInAsync()).Status);
        return browser;
    }
}
