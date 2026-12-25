using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>Paying somebody by their phone number: what the two people do and see, and what nobody can do.</summary>
public sealed class PayTests(PayzoServer server)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Money_goes_from_one_bank_to_the_other_and_both_people_see_it()
    {
        var (payer, recipient) = (await server.NewPersonAsync("jasmine"), await server.NewPersonAsync("cloud"));

        // What the payer sees before they approve.
        var intent = await payer.PrepareAsync("0" + recipient.Phone[4..], 125_050, "  العشاء 🍕 ");
        Assert.Equal(HttpStatusCode.Created, intent.Status);
        Assert.Equal((125_050, "SYP", 0), (NumberIn(intent, "amount"), TextIn(intent, "currency"), NumberIn(intent, "fee")));
        Assert.Equal((recipient.Name, "العشاء 🍕"), (TextIn(intent, "recipient"), TextIn(intent, "note")));
        Assert.Equal(payer.AccountNumber[^4..], intent.Body.GetProperty("from").GetProperty("ending").GetString());
        Assert.Equal("بنك الياسمين التجريبي", intent.Body.GetProperty("from").GetProperty("bank").GetString());
        Assert.InRange(intent.Body.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow, TimeSpan.FromSeconds(100), TimeSpan.FromMinutes(2));
        Assert.Equal((25_000_000, 25_000_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient))); // nothing has moved

        var approved = await payer.ApproveAsync(intent.Body.GetProperty("id").GetGuid());
        Assert.Equal((HttpStatusCode.Created, "sending"), (approved.Status, TextIn(approved, "state")));
        var payment = approved.Body.GetProperty("id").GetGuid();
        var sent = await payer.UntilAsync(payment, "completed");
        var received = await recipient.UntilAsync(payment, "completed");

        Assert.Equal((24_874_950, 25_125_050), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
        Assert.Equal(("out", recipient.Name, 125_050, 0, "العشاء 🍕"), (TextIn(sent, "direction"), TextIn(sent, "person"), NumberIn(sent, "amount"), NumberIn(sent, "fee"), TextIn(sent, "note")));
        Assert.Equal(("in", payer.Name, 125_050, "العشاء 🍕"), (TextIn(received, "direction"), TextIn(received, "person"), NumberIn(received, "amount"), TextIn(received, "note")));
        Assert.Equal(JsonValueKind.Null, received.Body.GetProperty("fee").ValueKind);
        foreach (var record in (Answer[])[sent, received])
        {
            Assert.Equal($"{payment:N}", TextIn(record, "number")); // both banks know it by this
            Assert.InRange(record.Body.GetProperty("leftAt").GetDateTimeOffset() - record.Body.GetProperty("at").GetDateTimeOffset(), TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(20));
            Assert.Equal((JsonValueKind.Null, JsonValueKind.Null, false, false), (
                record.Body.GetProperty("backAt").ValueKind, record.Body.GetProperty("usuallyBy").ValueKind, record.Body.GetProperty("isOverdue").GetBoolean(), record.Body.GetProperty("isReported").GetBoolean()));
        }

        // Both have it in Activity, each with their own account and nothing about the other one's.
        foreach (var (person, other) in ((Person, Person)[])[(payer, recipient), (recipient, payer)])
        {
            var activity = await person.Browser.GetAsync("/payments");
            var one = Assert.Single(activity.Body.GetProperty("payments").EnumerateArray());
            Assert.Equal(payment, one.GetProperty("id").GetGuid());
            Assert.Equal(person.AccountNumber[^4..], one.GetProperty("account").GetProperty("ending").GetString());
            Assert.Equal(
                "id number direction state reason person amount currency fee note account bank ending at changedAt leftAt backAt amountBack usuallyBy isOverdue isReported",
                string.Join(' ', one.EnumerateObject().SelectMany(field => field.Value.ValueKind == JsonValueKind.Object ? [field.Name, .. field.Value.EnumerateObject().Select(inner => inner.Name)] : (string[])[field.Name])));
            Assert.DoesNotContain(other.AccountNumber, activity.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(person == payer ? "الغيمة التجريبي" : "الياسمين", activity.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(other.Phone[4..], activity.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_payment_its_step_its_entry_its_event_and_its_records_are_there_together()
    {
        var (payer, recipient) = (await server.NewPersonAsync("jasmine"), await server.NewPersonAsync("cloud"));
        var intent = await payer.IntentAsync(recipient, 50_000);
        var payment = (await payer.ApproveAsync(intent)).Body.GetProperty("id").GetGuid();
        await payer.UntilAsync(payment, "completed");

        Assert.Equal(
            [
                "sending: bank/jasmine/pending -50000, bank/cloud/pending +50000",
                "completed: bank/jasmine/pending +50000, bank/cloud/pending -50000, bank/jasmine/final -50000, bank/cloud/final +50000",
            ],
            await server.LedgerOfAsync(payment));
        Assert.Equal("sending completed", await server.StepsOfAsync(payment));
        Assert.Equal("sending completed", await server.AskAsync($$"""select string_agg("Content"::jsonb -> 'Value' ->> 'Step', ' ' order by "Added") from events.published where "Content" like '%{{payment}}%'"""));

        // Who approved what, with what and when, and with which of the two tokens Payzo spoke to the bank.
        var (payerId, recipientId) = (await server.IdOfAsync(payer.Phone), await server.IdOfAsync(recipient.Phone));
        var log = await server.AskAsync($"select string_agg(who || ' ' || what || ' ' || details, E'\n' order by id) from admin.audit_records where payment_id = '{payment}'");
        Assert.Contains($$"""customer/{{payerId}} payment-approved {"intent":"{{intent}}","with":"pin","amount":50000,"fee":0,"recipient":"{{recipientId}}"}""", log, StringComparison.Ordinal);
        Assert.Contains("""payzo payment-sent {"with":"payer"}""", log, StringComparison.Ordinal);
        Assert.Contains("""payzo payment-step {"from":"sending","to":"completed","reason":null,"bankCode":"ACCC","askedWith":"payzo"}""", log, StringComparison.Ordinal);
        Assert.Equal(2, log.Split("ledger-entry").Length - 1);
        foreach (var secret in (string[])[payer.Name, recipient.Name, payer.AccountNumber, recipient.AccountNumber, payer.Phone[4..], recipient.Phone[4..]])
        {
            Assert.DoesNotContain(secret, log, StringComparison.Ordinal);
        }
    }

    /// <summary>If one of the parts can't be saved, there is no payment, and nobody hears of one.</summary>
    [Theory]
    [InlineData("ledger.lines")]
    [InlineData("admin.audit_records")]
    [InlineData("events.published")]
    [InlineData("payments.records")]
    [InlineData("payments.first_results")] // saved last, after the event
    public async Task A_payment_is_saved_whole_or_not_at_all(string broken)
    {
        var name = $"payzo_broken_{broken.Replace('.', '_')}";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.StartCarrying(database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var (intent, key) = (await payer.IntentAsync(recipient, 50_000), Guid.NewGuid());
        await server.AskAsync($"revoke insert on {broken} from payzo_app", name);

        Assert.Equal(HttpStatusCode.InternalServerError, (await payer.ApproveAsync(intent, key: key)).Status);

        Assert.Equal("0 0 0 0 0 1", await server.AskAsync(
            """
            select concat_ws(' ', (select count(*) from payments.payments), (select count(*) from payments.steps), (select count(*) from payments.records),
              (select count(*) from events.published), (select count(*) from ledger.entries), (select count(*) from payments.first_results)) -- that of the intent
            """, name));
        Assert.Equal(25_000_000, await server.MoneyAsync(payer));

        // Nothing is in the way of trying again with the same key.
        await server.AskAsync($"grant insert on {broken} to payzo_app", name);
        var again = await payer.ApproveAsync(intent, key: key);
        Assert.Equal(HttpStatusCode.Created, again.Status);
        await payer.UntilAsync(again.Body.GetProperty("id").GetGuid(), "completed");
        Assert.Equal(24_950_000, await server.MoneyAsync(payer));
    }

    [Fact]
    public async Task Approving_the_same_payment_again_moves_no_more_money_and_gives_the_same_payment()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var intent = await payer.IntentAsync(recipient, 50_000);

        // At the same moment, each with a key of its own.
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => (payer with { Browser = payer.Browser.Copy() }).ApproveAsync(intent)));
        var payment = Assert.Single(answers.Select(answer => answer.Body.GetProperty("id").GetGuid()).Distinct());
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.Created, answer.Status));
        await payer.UntilAsync(payment, "completed");

        // And later, also when the two minutes are over.
        var later = await payer.ApproveAsync(intent);
        Assert.Equal((HttpStatusCode.Created, payment, "completed"), (later.Status, later.Body.GetProperty("id").GetGuid(), TextIn(later, "state")));
        Assert.Equal(payment, (await payer.Browser.GetAsync($"/payment-intents/{intent}")).Body.GetProperty("paymentId").GetGuid());
        Assert.Equal((24_950_000, 25_050_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
        Assert.Equal("1", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
    }

    [Fact]
    public async Task An_intent_lasts_for_two_minutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync());
        var (early, late) = (await payer.IntentAsync(recipient, 100), await payer.IntentAsync(recipient, 200));

        clock.Advance(TimeSpan.FromSeconds(119));
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(early)).Status);
        clock.Advance(TimeSpan.FromSeconds(1));
        var over = await payer.ApproveAsync(late);
        Assert.Equal((HttpStatusCode.Conflict, "intent-over"), (over.Status, over.Problem));

        // The first one was approved in time, and that stays so.
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(early)).Status);
        Assert.Equal("0", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{late}'"));
    }

    [Fact]
    public async Task Nobody_approves_with_a_wrong_PIN_or_for_somebody_else()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var intent = await payer.IntentAsync(recipient, 50_000);

        Assert.Equal("wrong-pin", (await payer.ApproveAsync(intent, "999111")).Problem);
        // The recipient knows the id somehow. For them it isn't there, whatever their PIN.
        foreach (var unknown in (Answer[])[await recipient.ApproveAsync(intent), await recipient.ApproveAsync(Guid.NewGuid()), await recipient.Browser.GetAsync($"/payment-intents/{intent}")])
        {
            Assert.Equal((HttpStatusCode.NotFound, "unknown-intent"), (unknown.Status, unknown.Problem));
        }

        Assert.Equal("0", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent)).Status); // the wrong one used nothing up
    }

    /// <summary>No passkey approves a payment yet (#35), so none may pass for one.</summary>
    [Fact]
    public async Task Face_ID_does_not_approve_a_payment_yet()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var face = new PasskeyMaker();
        var intent = await payer.IntentAsync(recipient, 50_000);
        await payer.Browser.ApproveAsync("addPasskey");
        await payer.Browser.TurnOnFaceIdAsync(face);
        var signed = face.Use(await payer.Browser.AskAsync("/session/unlock/options")); // for another purpose

        var refused = await payer.Browser.PostWithKeyAsync("/payments", new { intentId = intent, passkey = signed });

        Assert.Equal((HttpStatusCode.BadRequest, "pin-needed"), (refused.Status, refused.Problem));
        Assert.Equal("0", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
    }

    [Fact]
    public async Task Without_a_bank_nobody_pays_and_nobody_is_paid()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var without = new Browser(server.Http);
        var number = await without.SignUpWithNewNumberAsync();

        var paying = await (recipient with { Browser = without }).PrepareAsync(payer.Phone, 100);
        Assert.Equal((HttpStatusCode.Conflict, "no-linked-account"), (paying.Status, paying.Problem));
        Assert.Equal("not-on-payzo", (await payer.PrepareAsync(number, 100)).Problem);
        Assert.Equal("own-number", (await payer.PrepareAsync(payer.Phone, 100)).Problem);
        var strange = await (payer with { Account = recipient.Account }).PrepareAsync(recipient.Phone, 100);
        Assert.Equal((HttpStatusCode.NotFound, "unknown-account"), (strange.Status, strange.Problem));
    }

    /// <summary>
    /// ADR 0008: a connection is used for payments only once it has shown all seven rules of ADR 0004. Here one of two has shown six. People
    /// can have an account there and see it, and that is all. The payer never reads that the recipient's bank is the reason.
    /// </summary>
    [Fact]
    public async Task Nobody_pays_from_or_to_a_bank_that_has_not_shown_all_seven_rules()
    {
        await using var stage = Stage.Build(server, apart: true, settings: ("Banks:Gateways:1:KeepsRules:LinesCanBeRecognised", "false"));
        var (safe, other, unsafePerson) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));

        var from = await unsafePerson.PrepareAsync(safe.Phone, 75_000);
        Assert.Equal((HttpStatusCode.Conflict, "bank-without-payments"), (from.Status, from.Problem));
        var to = await safe.PrepareAsync(unsafePerson.Phone, 75_000);
        Assert.Equal((HttpStatusCode.NotFound, "not-on-payzo"), (to.Status, to.Problem));

        Assert.Single(await unsafePerson.Browser.AccountsAsync());
        Assert.Equal("completed", await stage.TurnAsync(await safe.PayAsync(other, 75_000)));
    }

    /// <summary>Each of the seven counts. This looks only at the setting, and the one above at what follows from it.</summary>
    [Fact]
    public async Task Each_of_the_seven_rules_is_needed()
    {
        Assert.True(await IsFitAsync());
        foreach (var rule in (string[])[
            "RepeatMovesNoMoney", "KnowsBeforeItStarts", "StartsNothingThatRanOut", "RemembersPayments", "AnswersFromOneMoment", "FinalStatusStays", "LinesCanBeRecognised"])
        {
            Assert.Equal((rule, false), (rule, await IsFitAsync(($"Banks:Gateways:0:KeepsRules:{rule}", "false"))));
        }

        async Task<bool> IsFitAsync(params (string, string)[] settings)
        {
            await using var copy = server.Start(settings: settings);
            await using var scope = copy.Services.CreateAsyncScope();
            return scope.ServiceProvider.GetRequiredService<IBankPayments>().IsFitForPayments("jasmine");
        }
    }

    /// <summary>
    /// The bank was taken off the list while one payment was only prepared, one was saved, and one had already gone out. Nothing new goes out,
    /// and the payer reads at once that nothing left their account. What became of the third one, only the bank can say, so Payzo asks it.
    /// </summary>
    [Fact]
    public async Task A_bank_that_is_not_fit_for_payments_any_more_is_sent_nothing_and_still_asked()
    {
        const string name = "payzo_not_fit";
        var database = await server.NewDatabaseAsync(name);
        await using var first = server.Start(settings: database); // it never gets to sending
        var (payer, recipient) = (await server.NewPersonAsync(copy: first.Http), await server.NewPersonAsync(copy: first.Http));
        using var unused = ECDsa.Create();
        var messenger = new Messenger { BankKey = unused, Orders = Messenger.AnswerLost, Questions = Messenger.Lost };
        var sent = await payer.PayAsync(recipient, 100);
        await using (server.StartCarrying(database, services: services => Stage.Listen(services, messenger)))
        {
            for (var i = 0; messenger.AllQuestions is []; i++) // so the order has been there before
            {
                Assert.True(i < 400, "Nobody has sent it.");
                await Task.Delay(50, Cancelled);
            }
        }

        var (saved, prepared) = (await payer.PayAsync(recipient, 200), await payer.IntentAsync(recipient, 300));

        await using var after = server.StartCarrying(database, settings: ("Banks:Gateways:0:KeepsRules:LinesCanBeRecognised", "false"));
        var again = payer with { Browser = payer.Browser.Copy(after.Http) };
        Assert.Equal((HttpStatusCode.Conflict, "bank-without-payments"), await again.ApproveAsync(prepared) is var answer ? (answer.Status, answer.Problem) : default);
        var refused = await again.UntilAsync(saved, "refused");
        Assert.Equal("notSentByPayzo", refused.Body.GetProperty("reason").GetString()); // nobody asked a bank
        Assert.Equal("", await server.AskAsync($"select sent_at from payments.payments where id = '{saved}'", name));
        await again.UntilAsync(sent, "completed");
        Assert.Equal(25_000_000 - 100, await server.MoneyAsync(payer));
    }

    [Fact]
    public async Task The_payer_chooses_which_of_their_accounts_pays()
    {
        var (payer, recipient) = (await server.NewPersonAsync("jasmine"), await server.NewPersonAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.LinkAsync(server.Bank, "cloud")).Status);
        var second = (await payer.Browser.GetAsync("/linked-accounts")).Body[1];

        var payment = await (payer with { Account = second.GetProperty("id").GetGuid() }).PayAsync(recipient, 50_000);

        var sent = await payer.UntilAsync(payment, "completed");
        Assert.Equal(second.GetProperty("ending").GetString(), sent.Body.GetProperty("account").GetProperty("ending").GetString());
        Assert.Equal((25_000_000, 25_050_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
        Assert.StartsWith("sending: bank/cloud/pending -50000, bank/jasmine/pending +50000", (await server.LedgerOfAsync(payment))[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// A couple gave one phone number to two banks, so his accounts and hers are in one Payzo account. Whoever pays them, and
    /// whoever gets money from them, has to read the name of the one whose account it is. The money goes to the youngest of three.
    /// </summary>
    [Fact]
    public async Task The_name_is_that_of_the_account_and_the_money_goes_where_it_should_arrive()
    {
        var (payer, couple) = (await server.NewPersonAsync(), await server.NewPersonAsync("jasmine"));
        await couple.Browser.LinkAtAsync(server.Bank, "jasmine");
        var (his, hers) = (couple.Name, "سلمى البيت الثاني"); // the test bank gives nobody this name
        var accounts = await couple.Browser.LinkAsSomebodyElseAsync(server, couple.Phone, hers);
        var before = await payer.PayAsync(couple, 100);
        Assert.Equal(his, TextIn(await payer.UntilAsync(before, "completed"), "person"));

        Assert.Equal(HttpStatusCode.NoContent, (await couple.Browser.ReceiveAtAsync(accounts[2].Id)).Status);
        var again = await payer.PrepareAgainAsync(before, 50_000);
        Assert.Equal((hers, hers), (TextIn(await payer.PrepareAsync(couple.Phone, 200), "recipient"), TextIn(again, "recipient")));
        var payment = (await payer.ApproveAsync(again.Body.GetProperty("id").GetGuid())).Body.GetProperty("id").GetGuid();
        Assert.Equal(hers, TextIn(await payer.UntilAsync(payment, "completed"), "person"));
        var there = await server.AskAsync($"select number from core.accounts join core.people on id = person_id where phone_number = '{couple.Phone}' and accounts.bank = 'cloud'", "test_bank_core");
        Assert.Equal((25_050_000, 25_000_100), (await server.MoneyAsync(couple with { AccountNumber = there }), await server.MoneyAsync(couple)));

        // And the other way round: from whom the money comes.
        foreach (var (account, name) in ((ShownAccount, string)[])[(accounts[0], his), (accounts[2], hers)])
        {
            var back = await (couple with { Account = Guid.Parse(account.Id) }).PayAsync(payer, 300);
            Assert.Equal(name, TextIn(await payer.UntilAsync(back, "completed"), "person"));
        }
    }

    /// <summary>
    /// A receipt says who paid. That is the name of the account that the money came from, and not that of the one in which this person
    /// gets money today. It stays when the account is gone.
    /// </summary>
    [Fact]
    public async Task A_payment_says_who_paid_to_both_sides_also_after_the_account_was_removed()
    {
        var (couple, friend) = (await server.NewPersonAsync("jasmine"), await server.NewPersonAsync("cloud"));
        var (his, hers) = (couple.Name, "سلمى البيت الثاني"); // two people with one phone number
        var accounts = await couple.Browser.LinkAsSomebodyElseAsync(server, couple.Phone, hers);
        var fromHim = await couple.PayAsync(friend, 100);
        var fromHer = await (couple with { Account = Guid.Parse(accounts[1].Id) }).PayAsync(friend, 200);
        var fromFriend = await friend.PayAsync(couple, 300);
        foreach (var payment in (Guid[])[fromHim, fromHer, fromFriend])
        {
            await couple.UntilAsync(payment, "completed");
        }

        Assert.Equal(HttpStatusCode.NoContent, (await couple.Browser.RemoveAsync(accounts[1].Id)).Status);

        foreach (var (payment, payer) in ((Guid, string)[])[(fromHim, his), (fromHer, hers), (fromFriend, friend.Name)])
        {
            foreach (var reader in (Person[])[couple, friend])
            {
                Assert.Equal((payment, payer), (payment, TextIn(await reader.Browser.GetAsync($"/payments/{payment}"), "payer")));
            }
        }

        // Lists don't have it, and nobody else gets an answer.
        var list = await couple.Browser.GetAsync("/payments");
        Assert.All(list.Body.GetProperty("payments").EnumerateArray(), one => Assert.False(one.TryGetProperty("payer", out _)));
        var stranger = await server.NewPersonAsync();
        var refused = await stranger.Browser.GetAsync($"/payments/{fromHer}");
        Assert.Equal((HttpStatusCode.NotFound, "unknown-payment"), (refused.Status, refused.Problem));
        Assert.DoesNotContain(hers, refused.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Between looking and approving, the recipient lets money arrive somewhere else, or their bank corrects the name. What the payer saw
    /// isn't true now, so they look once more. If the recipient has no account any more, there is nothing to look at, and the payer reads the
    /// same as whoever looks for them.
    /// </summary>
    [Theory]
    [InlineData("another account")]
    [InlineData("another name")]
    [InlineData("no account")]
    [InlineData("nobody has chosen it")] // it only has the place, after they removed the one that they had chosen (ADR 0004)
    public async Task Nobody_pays_an_account_or_a_name_that_they_have_not_seen(string change)
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync("jasmine"));
        var accounts = await recipient.Browser.LinkAtAsync(server.Bank, "cloud");
        var intent = await payer.IntentAsync(recipient, 50_000);

        switch (change)
        {
            case "another account":
                Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.ReceiveAtAsync(accounts[1].Id)).Status);
                break;
            case "another name":
                await server.RenameAtTheBankAsync(recipient.Phone, "سلمى الاسم الجديد", "jasmine");
                Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.LinkAsync(server.Bank, "jasmine", Linking.UseAccount)).Status);
                break;
            case "nobody has chosen it":
                await server.AskAsync($"update banks.receiving_accounts set is_chosen = false where account_id = '{accounts[0].Id}'");
                break;
            default:
                Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.RemoveAsync(accounts[1].Id)).Status);
                Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.RemoveAsync(accounts[0].Id)).Status);
                break;
        }

        var refused = await payer.ApproveAsync(intent);
        var arrivesNowhere = change is "no account" or "nobody has chosen it";
        Assert.Equal(arrivesNowhere ? (HttpStatusCode.NotFound, "not-on-payzo") : (HttpStatusCode.Conflict, "recipient-changed"), (refused.Status, refused.Problem));
        Assert.Equal("0", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));

        var next = await payer.PrepareAsync(recipient.Phone, 50_000);
        Assert.Equal(arrivesNowhere ? "not-on-payzo" : null, next.Problem);
        if (next.Problem is null)
        {
            Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(next.Body.GetProperty("id").GetGuid())).Status);
        }
    }

    /// <summary>Making an intent names the recipient too. So it counts like looking somebody up, and not twice.</summary>
    [Fact]
    public async Task Preparing_a_payment_is_no_way_around_the_limit_for_looking_people_up()
    {
        await using var copy = server.Start(settings: ("Payments:MostNewPeopleADay", "2"));
        var (payer, known) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync());

        Assert.Equal(HttpStatusCode.OK, (await payer.Browser.PostAsync("/recipients/search", new { phone = known.Phone })).Status);
        Assert.Equal(HttpStatusCode.Created, (await payer.PrepareAsync(known.Phone, 100)).Status);
        var second = await payer.PrepareAsync(Browser.NewNumber(), 100);
        Assert.Equal(("not-on-payzo", "\"new-people\";r=0"), (second.Problem, second.Headers.GetValues("RateLimit").Last().Split(";t=")[0]));

        Assert.Equal("too-many-people", (await payer.PrepareAsync(Browser.NewNumber(), 100)).Problem);
        Assert.Equal(HttpStatusCode.Created, (await payer.PrepareAsync(known.Phone, 100)).Status);
    }

    [Theory]
    [InlineData("\"amount\": 0")]
    [InlineData("\"amount\": -5")]
    [InlineData("\"amount\": 12.5")]
    [InlineData("\"amount\": \"100\"")]
    [InlineData("\"amount\": 9007199254740992")]
    [InlineData("\"amount\": 100, \"currency\": \"USD\"")]
    [InlineData("\"amount\": 100, \"fee\": 0")]
    [InlineData("\"amount\": 100, \"note\": \"a\\nb\"")]
    [InlineData("\"amount\": 100, \"note\": \"a\\u0000b\"")]
    [InlineData("\"amount\": 100, \"note\": \"\\u202E00.001\"")] // turns around how the rest is read
    [InlineData("\"amount\": 100, \"note\": \"{long}\"")]
    [InlineData("\"amount\": 100, \"samePersonAs\": \"019b0000-0000-7000-8000-000000000001\"")] // a number and an earlier payment
    public async Task An_intent_that_makes_no_sense_is_refused(string wrong)
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var body = $$"""{ "fromAccountId": "{{payer.Account}}", "phone": "{{recipient.Phone}}", {{wrong.Replace("{long}", new('a', 81), StringComparison.Ordinal)}} }""";

        Assert.Equal(HttpStatusCode.BadRequest, (await payer.Browser.PostWithKeyAsync("/payment-intents", body)).Status);
    }

    /// <summary>It is stored and given back exactly as somebody wrote it. The app shows it as text.</summary>
    [Fact]
    public async Task A_note_is_plain_text()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        const string note = "<b>\u200Fشكراً\u200E</b> & \"'; drop table payments.payments; --";

        var payment = await payer.PayAsync(recipient, 100, note);

        Assert.Equal(note, TextIn(await recipient.UntilAsync(payment, "completed"), "note"));
        Assert.Equal(JsonValueKind.Null, (await payer.PrepareAsync(recipient.Phone, 100, "   ")).Body.GetProperty("note").ValueKind);
    }

    /// <summary>
    /// What keeps somebody from paying the same twice by mistake. The server decides: wait as long as the first one can still
    /// arrive or not, and only ask if it has left or has just arrived.
    /// </summary>
    [Fact]
    public async Task An_intent_says_whether_the_same_was_paid_before_and_whether_it_can_be_paid_again()
    {
        const string name = "payzo_same_payment";
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(clock, database); // it doesn't send, so the payment stays on its way
        var (payer, recipient, other) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var early = await payer.IntentAsync(recipient, 50_000); // prepared before, in another window
        var payment = await payer.PayAsync(recipient, 50_000, "العشاء");

        foreach (var different in (Answer[])[await payer.PrepareAsync(recipient.Phone, 50_001), await payer.PrepareAsync(other.Phone, 50_000), await other.PrepareAsync(recipient.Phone, 50_000)])
        {
            Assert.Equal(JsonValueKind.Null, different.Body.GetProperty("samePayment").ValueKind);
        }

        foreach (var (state, mayPayAgain) in ((string, bool?)[])[("sending", false), ("checking", false), ("settled", true), ("completed", true), ("refused", null), ("returned", null)])
        {
            await server.AskAsync($"update payments.payments set state = '{state}' where id = '{payment}'; update payments.records set state = '{state}' where payment_id = '{payment}'", name);
            var intent = (await payer.PrepareAsync(recipient.Phone, 50_000)).Body;
            var same = intent.GetProperty("samePayment");
            Assert.Equal((state, mayPayAgain), (state, same.ValueKind == JsonValueKind.Null ? null : same.GetProperty("mayPayAgain").GetBoolean()));
            if (mayPayAgain is not null)
            {
                // It is there as a row of Activity.
                var first = same.GetProperty("payment");
                Assert.Equal((payment, state, recipient.Name, "العشاء"), (first.GetProperty("id").GetGuid(), first.GetProperty("state").GetString(), first.GetProperty("person").GetString(), first.GetProperty("note").GetString()));
            }

            if (mayPayAgain is false)
            {
                // Whatever the app does: neither the new one goes through, nor the one from the other window.
                foreach (var second in (Guid[])[intent.GetProperty("id").GetGuid(), early])
                {
                    var refused = await payer.ApproveAsync(second);
                    Assert.Equal((state, HttpStatusCode.Conflict, "same-payment-underway"), (state, refused.Status, refused.Problem));
                }

                clock.Advance(TimeSpan.FromSeconds(30));
            }
        }

        // "A moment ago" ends after ten minutes, and it is a setting.
        await server.AskAsync($"update payments.payments set state = 'completed' where id = '{payment}'; update payments.records set state = 'completed' where payment_id = '{payment}'", name);
        clock.Advance(TimeSpan.FromMinutes(10));
        await payer.Browser.UnlockAsync();
        Assert.Equal(JsonValueKind.Null, (await payer.PrepareAsync(recipient.Phone, 50_000)).Body.GetProperty("samePayment").ValueKind);
        Assert.Equal("1", await server.AskAsync("select count(*) from payments.payments", name));
    }

    /// <summary>Two windows, each with an intent of its own for the same thing, and both are approved at the same moment.</summary>
    [Fact]
    public async Task The_same_amount_to_the_same_person_is_not_paid_twice_at_the_same_moment()
    {
        await using var copy = server.Start(settings: server.QuietDatabase); // it doesn't send, so nothing ends meanwhile
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var intents = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            intents.Add(await payer.IntentAsync(recipient, 50_000));
        }

        var answers = await Task.WhenAll(intents.Select(intent => (payer with { Browser = payer.Browser.Copy() }).ApproveAsync(intent)));

        Assert.Single(answers, answer => answer.Status == HttpStatusCode.Created);
        Assert.Equal(3, answers.Count(answer => answer.Problem == "same-payment-underway"));
    }

    /// <summary>
    /// Whoever approves an intent has been told what was paid before it was made. Of anything paid after that, nobody has asked them:
    /// a second window, or an approval that got lost and arrives after another one was paid. So it is refused, and a new intent asks.
    /// </summary>
    /// <param name="paid">Which of the two is paid first.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task What_was_prepared_before_the_same_was_paid_is_refused_and_a_new_one_asks(int paid)
    {
        var (payer, recipient, other) = (await server.NewPersonAsync(), await server.NewPersonAsync(), await server.NewPersonAsync());
        Guid[] intents = [await payer.IntentAsync(recipient, 50_000), await payer.IntentAsync(recipient, 50_000)];
        Guid[] different = [await payer.IntentAsync(recipient, 50_001), await payer.IntentAsync(other, 50_000)];
        var key = Guid.NewGuid();
        var first = (await payer.ApproveAsync(intents[paid], key: key)).Body.GetProperty("id").GetGuid();
        await payer.UntilAsync(first, "completed");

        // The app reads it before anybody types a PIN, and approving looks once more.
        var named = (await payer.Browser.GetAsync($"/payment-intents/{intents[1 - paid]}")).Body.GetProperty("samePayment");
        Assert.Equal((first, true, true), (named.GetProperty("payment").GetProperty("id").GetGuid(), named.GetProperty("mayPayAgain").GetBoolean(), named.GetProperty("wasPaidSince").GetBoolean()));
        var late = await payer.ApproveAsync(intents[1 - paid]);

        Assert.Equal((HttpStatusCode.Conflict, "same-payment-since"), (late.Status, late.Problem));
        Assert.Equal(24_950_000, await server.MoneyAsync(payer));
        // Another amount, or somebody else, is another matter.
        foreach (var intent in different)
        {
            Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent)).Status);
        }

        // The new one says what was paid before it, so whoever approves that means it.
        var asks = (await payer.PrepareAsync(recipient.Phone, 50_000)).Body;
        var question = asks.GetProperty("samePayment");
        Assert.Equal((true, false), (question.GetProperty("mayPayAgain").GetBoolean(), question.GetProperty("wasPaidSince").GetBoolean()));
        var second = await payer.ApproveAsync(asks.GetProperty("id").GetGuid());
        Assert.Equal((HttpStatusCode.Created, null), (second.Status, second.Problem));
        await payer.UntilAsync(second.Body.GetProperty("id").GetGuid(), "completed");

        // The first request, sent again, still gets its own payment, also with another key.
        foreach (var again in (Answer[])[await payer.ApproveAsync(intents[paid], key: key), await payer.ApproveAsync(intents[paid])])
        {
            Assert.Equal((HttpStatusCode.Created, first), (again.Status, again.Body.GetProperty("id").GetGuid()));
        }
    }

    /// <summary>
    /// There can be an older one too, about which the person was asked. The one since then counts more, also if the older one says more:
    /// nobody knows yet whether that one arrived.
    /// </summary>
    [Fact]
    public async Task Of_two_payments_an_intent_names_the_one_that_nobody_was_asked_about()
    {
        // It doesn't send, so the test says how they stand. And what nobody was asked about counts, however long ago it arrived.
        await using var copy = server.Start(settings: [server.QuietDatabase, ("Payments:AskAgainFor", "00:00:00")]);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var old = await payer.PayAsync(recipient, 50_000);
        await SetStateAsync(old, "settled");
        var (one, other) = (await payer.IntentAsync(recipient, 50_000), await payer.IntentAsync(recipient, 50_000));
        Assert.Equal((old, false), await NamedAsync());

        var since = (await payer.ApproveAsync(other)).Body.GetProperty("id").GetGuid();
        await SetStateAsync(since, "completed");

        Assert.Equal((since, true), await NamedAsync());
        Assert.Equal("same-payment-since", (await payer.ApproveAsync(one)).Problem);

        async Task<(Guid Payment, bool WasPaidSince)> NamedAsync()
        {
            var same = (await payer.Browser.GetAsync($"/payment-intents/{one}")).Body.GetProperty("samePayment");
            return (same.GetProperty("payment").GetProperty("id").GetGuid(), same.GetProperty("wasPaidSince").GetBoolean());
        }
    }

    /// <summary>Only money that has left, or may have, stands in the way.</summary>
    [Theory]
    [InlineData("sending", "same-payment-underway")]
    [InlineData("checking", "same-payment-underway")]
    [InlineData("settled", "same-payment-since")]
    [InlineData("completed", "same-payment-since")]
    [InlineData("refused", null)]
    [InlineData("returned", null)]
    public async Task How_the_first_payment_stands_decides_what_becomes_of_one_that_was_prepared_before_it(string state, string? problem)
    {
        await using var copy = server.Start(settings: server.QuietDatabase); // it doesn't send, so the test says how it stands
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var early = await payer.IntentAsync(recipient, 50_000);
        await SetStateAsync(await payer.PayAsync(recipient, 50_000), state);

        Assert.Equal(problem, (await payer.ApproveAsync(early)).Problem);
    }

    /// <summary>However many windows there are, and whichever copy of the server they reach, one of them pays.</summary>
    [Fact]
    public async Task Of_fifty_that_were_prepared_for_the_same_one_is_paid_whenever_they_come()
    {
        var database = await server.NewDatabaseAsync("payzo_fifty_of_the_same");
        await using var one = server.StartCarrying(database, services: Trust);
        await using var other = server.StartWith(Trust, settings: database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: one.Http), await server.NewPersonAsync(copy: one.Http));
        var intents = new List<Guid>();
        for (var i = 0; i < 50; i++)
        {
            intents.Add(await payer.IntentAsync(recipient, 50_000));
        }

        // The others come while the first is on its way, or when it has just arrived.
        var answers = await ApproveAllAsync();
        var paid = Assert.Single(answers, answer => answer.Status == HttpStatusCode.Created).Body.GetProperty("id").GetGuid();
        Assert.Equal(49, answers.Count(answer => answer.Problem is "same-payment-underway" or "same-payment-since"));
        await payer.UntilAsync(paid, "completed");

        // Now nothing is on its way any more.
        answers = await ApproveAllAsync();
        Assert.Equal(paid, Assert.Single(answers, answer => answer.Status == HttpStatusCode.Created).Body.GetProperty("id").GetGuid());
        Assert.Equal(49, answers.Count(answer => answer.Problem == "same-payment-since"));
        Assert.Equal(24_950_000, await server.MoneyAsync(payer));

        Task<Answer[]> ApproveAllAsync() => Task.WhenAll(intents.Select(
            (intent, i) => (payer with { Browser = payer.Browser.Copy(i % 2 == 0 ? one.Http : other.Http) }).ApproveAsync(intent)));

        static void Trust(IServiceCollection services) => services.AddScoped<IApprovals, SendingLimitTests.AnyPinPays>();
    }

    /// <summary>
    /// One is approved at the moment in which the same is prepared in a second window. Until it is saved, nobody can see it. Whoever
    /// is first, the second window hears of it: right away, or when somebody approves it there. Otherwise nobody would ever ask.
    /// </summary>
    /// <param name="held">What keeps the two waiting: the turn that both take, or what an approval needs after that.</param>
    [Theory]
    [InlineData("payment/", false)]
    [InlineData("payment/", true)]
    [InlineData("banks.linked_accounts/", false)]
    public async Task What_is_prepared_while_the_same_is_being_paid_hears_of_it(string held, bool isPreparedFirst)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock, server.QuietDatabase);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var intent = await payer.IntentAsync(recipient, 50_000);
        var id = await server.AskAsync($"select customer_id from payments.intents where id = '{intent}'", PayzoServer.Quiet);
        await using var connection = new NpgsqlConnection(server.ConnectionOfOwner(PayzoServer.Quiet));
        await connection.OpenAsync(Cancelled);
        await using var before = await connection.BeginTransactionAsync(Cancelled);
        await using (var hold = new NpgsqlCommand($"select pg_advisory_xact_lock(hashtextextended('{held}{id}', 0))", connection, before))
        {
            await hold.ExecuteNonQueryAsync(Cancelled);
        }

        Func<Task<Answer>>[] windows = [() => payer.ApproveAsync(intent), () => (payer with { Browser = payer.Browser.Copy() }).PrepareAsync(recipient.Phone, 50_000)];
        var begun = new Task<Answer>[2];
        foreach (var (many, window) in (isPreparedFirst ? (int[])[1, 0] : [0, 1]).Index())
        {
            begun[window] = windows[window]();
            await Task.WhenAny(begun[window], UntilWaitingAsync(many + 1));
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        await before.CommitAsync(Cancelled);

        var (paid, second) = (await begun[0], await begun[1]);
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (paid.Status, second.Status));
        await SetStateAsync(paid.Body.GetProperty("id").GetGuid(), "completed");
        var isAsked = second.Body.GetProperty("samePayment").ValueKind != JsonValueKind.Null;
        Assert.True(
            isAsked || (await payer.ApproveAsync(second.Body.GetProperty("id").GetGuid())).Problem == "same-payment-since", "The same was paid twice, and nobody was asked.");

        async Task UntilWaitingAsync(int many)
        {
            var waiting = $"""
                select count(*) from pg_locks where locktype = 'advisory' and not granted
                  and ((classid::bigint << 32) | objid::bigint) in (hashtextextended('payment/{id}', 0), hashtextextended('banks.linked_accounts/{id}', 0))
                """;
            while (long.Parse(await server.AskAsync(waiting, PayzoServer.Quiet), System.Globalization.CultureInfo.InvariantCulture) < many)
            {
                await Task.Delay(20, Cancelled);
            }
        }
    }

    /// <summary>What a payment in the quiet database would have come to, for both people.</summary>
    private async Task SetStateAsync(Guid payment, string state) => await server.AskAsync(
        $"update payments.payments set state = '{state}' where id = '{payment}'; update payments.records set state = '{state}' where payment_id = '{payment}'", PayzoServer.Quiet);

    [Fact]
    public async Task Somebody_who_was_paid_before_can_be_paid_again_without_their_number()
    {
        await using var copy = server.Start(settings: [("Payments:MostNewPeopleADay", "2"), ("Payments:MostSentADay", "30000000")]); // the bank should refuse, not Payzo
        var (payer, first, second) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(), await server.NewPersonAsync());
        Assert.Empty((await payer.Browser.GetAsync("/recipients")).Body.GetProperty("people").EnumerateArray());
        await payer.UntilAsync(await payer.PayAsync(first, 100), "completed");
        var last = await payer.PayAsync(first, 200);
        await payer.UntilAsync(last, "completed");
        var refused = await payer.PayAsync(second, 25_000_001);
        await payer.UntilAsync(refused, "refused");

        // One row for each person who really got something, and nothing in it that says who they are to us.
        var people = (await payer.Browser.GetAsync("/recipients")).Body.GetProperty("people").EnumerateArray().ToList();
        Assert.Equal((first.Name, last), (Assert.Single(people).GetProperty("name").GetString(), people[0].GetProperty("lastPayment").GetGuid()));
        Assert.Equal("name lastPayment lastPaidAt", string.Join(' ', people[0].EnumerateObject().Select(field => field.Name)));

        // The two new people of this day are used up, and somebody known can still be paid.
        Assert.Equal("too-many-people", (await payer.PrepareAsync(Browser.NewNumber(), 100)).Problem);
        var again = await payer.PrepareAgainAsync(last, 300);
        Assert.Equal((HttpStatusCode.Created, first.Name), (again.Status, TextIn(again, "recipient")));
        // What was refused can be tried again too, with another amount.
        var smaller = await payer.PrepareAgainAsync(refused, 400);
        Assert.Equal((HttpStatusCode.Created, second.Name), (smaller.Status, TextIn(smaller, "recipient")));
        await payer.UntilAsync((await payer.ApproveAsync(again.Body.GetProperty("id").GetGuid())).Body.GetProperty("id").GetGuid(), "completed");
        Assert.Equal(25_000_600, await server.MoneyAsync(first));

        // Only for the one who has paid.
        foreach (var unknown in (Answer[])[await first.PrepareAgainAsync(last, 300), await payer.PrepareAgainAsync(Guid.NewGuid(), 300)])
        {
            Assert.Equal((HttpStatusCode.NotFound, "unknown-payment"), (unknown.Status, unknown.Problem));
        }
    }

    /// <summary>Each prepared payment is a row in the database, and nobody pays that often. The same request again isn't a new one.</summary>
    [Fact]
    public async Task There_is_a_limit_for_how_many_payments_somebody_prepares()
    {
        await using var copy = server.Start(settings: ("Payments:MostIntentsAnHour", "2"));
        var (payer, other) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var key = Guid.NewGuid();

        var first = await payer.PrepareAsync(other.Phone, 100, key: key);
        Assert.Equal("\"payment-intents\";r=1", first.Headers.GetValues("RateLimit").First().Split(";t=")[0]);
        Assert.Equal(first.Text, (await payer.PrepareAsync(other.Phone, 100, key: key)).Text);
        Assert.Equal(HttpStatusCode.Created, (await payer.PrepareAsync(other.Phone, 200)).Status);

        var refused = await payer.PrepareAsync(other.Phone, 300);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-intents"), (refused.Status, refused.Problem));
        Assert.InRange(int.Parse(refused.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture), 1, 3_600);
        Assert.Equal("2", await server.AskAsync($"select count(*) from payments.intents where customer_id = '{await server.IdOfAsync(payer.Phone)}'"));
        Assert.Equal(HttpStatusCode.Created, (await other.PrepareAsync(payer.Phone, 100)).Status); // each has their own
    }

    /// <summary>
    /// Somebody has a copy of one phone's cookie, and prepares payments on and on. That needs no PIN. The owner can still pay on
    /// another phone. All phones together have a limit too, so that nobody fills the database with many of them.
    /// </summary>
    [Fact]
    public async Task Whoever_uses_up_what_can_be_prepared_on_one_phone_leaves_the_others_theirs()
    {
        // This clock stands still, so all of this is in one hour.
        await using var copy = server.Start(
            new FakeTimeProvider(DateTimeOffset.UtcNow), ("Payments:MostIntentsAnHour", "2"), ("Payments:MostIntentsAnHourOnAllPhones", "5"));
        var (payer, other) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var thief = payer with { Browser = payer.Browser.Copy() };
        Assert.Equal([null, null, "too-many-intents", "too-many-intents", "too-many-intents"], await PrepareAsync(thief, 5));
        Assert.Equal(["too-many-intents"], await PrepareAsync(payer, 1)); // it is the same phone

        Assert.Equal([null, null, "too-many-intents"], await PrepareAsync(await OnNewPhoneAsync(), 3));
        Assert.Equal([null, "too-many-intents"], await PrepareAsync(await OnNewPhoneAsync(), 2)); // the fifth of this person

        async Task<string?[]> PrepareAsync(Person person, int count)
        {
            var problems = new List<string?>();
            for (var i = 0; i < count; i++)
            {
                problems.Add((await person.PrepareAsync(other.Phone, 100)).Problem);
            }

            return [.. problems];
        }

        async Task<Person> OnNewPhoneAsync()
        {
            var phone = new Browser(copy.Http);
            await phone.ProveAsync(payer.Phone);
            Assert.Equal(HttpStatusCode.NoContent, (await phone.SignInAsync()).Status);
            return payer with { Browser = phone };
        }
    }

    /// <summary>
    /// While a bank is silent, each payment there keeps others waiting. So one person can have only a few on their way, also when
    /// they approve all of them at the same moment. Money that has left isn't on its way in this sense, because that can stay so.
    /// </summary>
    [Fact]
    public async Task There_is_a_limit_for_how_many_payments_of_somebody_are_on_their_way()
    {
        await using var copy = server.Start(settings: [server.QuietDatabase, ("Payments:MostUnderway", "2")]); // it doesn't send, so they stay
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var intents = new List<Guid>();
        for (var i = 1; i <= 4; i++)
        {
            intents.Add(await payer.IntentAsync(recipient, i));
        }

        var answers = await Task.WhenAll(intents.Select(intent => (payer with { Browser = payer.Browser.Copy() }).ApproveAsync(intent)));
        Assert.Equal(2, answers.Count(answer => answer.Status == HttpStatusCode.Created));
        Assert.Equal(2, answers.Count(answer => answer is { Status: HttpStatusCode.Conflict, Problem: "too-many-underway" }));
        Assert.Equal("too-many-underway", (await payer.PrepareAsync(recipient.Phone, 5)).Problem); // before anybody types a PIN

        var paid = answers.First(answer => answer.Status == HttpStatusCode.Created).Body.GetProperty("id").GetGuid();
        await server.AskAsync($"update payments.payments set state = 'settled' where id = '{paid}'", PayzoServer.Quiet);
        Assert.Equal(HttpStatusCode.Created, (await payer.PrepareAsync(recipient.Phone, 5)).Status);
    }

    /// <summary>The first page shows what nobody knows the end of on top, wherever it would stand by its time.</summary>
    [Fact]
    public async Task The_latest_payments_begin_with_those_without_an_answer()
    {
        const string name = "payzo_latest";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(settings: database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var payments = new List<Guid>();
        foreach (var state in (string[])["checking", "completed", "settled", "sending", "refused", "completed", "returned"])
        {
            var payment = await payer.PayAsync(recipient, 100 * (payments.Count + 1));
            await server.AskAsync($"update payments.records set state = '{state}' where payment_id = '{payment}'", name);
            payments.Add(payment);
        }

        Assert.Equal([payments[3], payments[0], payments[6], payments[5], payments[4]], await LatestAsync(""));
        Assert.Equal([payments[3], payments[0]], await LatestAsync("?limit=2"));

        async Task<List<Guid>> LatestAsync(string query) =>
            [.. (await payer.Browser.GetAsync($"/payments/latest{query}")).Body.GetProperty("payments").EnumerateArray().Select(one => one.GetProperty("id").GetGuid())];
    }

    [Fact]
    public async Task Activity_comes_page_by_page_with_the_newest_first()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var payments = new List<Guid>();
        for (var i = 1; i <= 5; i++)
        {
            payments.Insert(0, await payer.PayAsync(recipient, 100 * i));
        }

        var (seen, older) = (new List<Guid>(), "");
        do
        {
            var page = await payer.Browser.GetAsync($"/payments?limit=2{older}");
            seen.AddRange(page.Body.GetProperty("payments").EnumerateArray().Select(one => one.GetProperty("id").GetGuid()));
            older = page.Body.GetProperty("older") is { ValueKind: JsonValueKind.String } next ? $"&before={next.GetString()}" : null;
        }
        while (older is not null);

        Assert.Equal(payments, seen);
        Assert.Equal(HttpStatusCode.BadRequest, (await payer.Browser.GetAsync("/payments?limit=0")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await payer.Browser.GetAsync("/payments?limit=101")).Status);
    }

    [Fact]
    public async Task Nobody_sees_a_payment_of_others_not_even_with_its_id()
    {
        var (payer, recipient, stranger) = (await server.NewPersonAsync(), await server.NewPersonAsync(), await server.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        await recipient.UntilAsync(payment, "completed");

        var (theirs, none) = (await stranger.Browser.GetAsync($"/payments/{payment}"), await stranger.Browser.GetAsync($"/payments/{Guid.NewGuid()}"));

        Assert.Equal((HttpStatusCode.NotFound, "unknown-payment"), (theirs.Status, theirs.Problem));
        Assert.Equal(none.Problem, theirs.Problem);
        Assert.Empty((await stranger.Browser.GetAsync("/payments")).Body.GetProperty("payments").EnumerateArray());

        // Nor does a query of the server that forgot its filter, whoever of the two it is for.
        foreach (var (person, seen) in ((Person, string)[])[(payer, "1 1 1"), (recipient, "0 0 1"), (stranger, "0 0 0")])
        {
            await using var connection = new NpgsqlConnection(server.AppDatabase);
            await connection.OpenAsync(Cancelled);
            await using var transaction = await connection.BeginTransactionAsync(Cancelled);
            await using var look = new NpgsqlCommand(
                $"""
                select set_config('payzo.customer_id', '{await server.IdOfAsync(person.Phone)}', true);
                select concat_ws(' ', (select count(*) from payments.intents), (select count(*) from payments.payments), (select count(*) from payments.records));
                """, connection);
            await using var reader = await look.ExecuteReaderAsync(Cancelled);
            await reader.NextResultAsync(Cancelled);
            await reader.ReadAsync(Cancelled);
            Assert.Equal((person.Name, seen), (person.Name, reader.GetString(0)));
        }
    }

    /// <summary>
    /// The database has a door for whoever takes care of unfinished payments, and it shows those of everybody. Here it is always open.
    /// Still nobody waits for the payments of somebody else, sends less because of them, or gets to know them. That the server
    /// names the payer each time also makes it fast: PostgreSQL then reads only their payments, and not all that are unfinished.
    /// </summary>
    [Fact]
    public async Task Everybody_has_only_their_own_payments_also_when_the_door_to_the_unfinished_ones_is_open()
    {
        var (setting, quiet) = server.QuietDatabase;
        var open = new NpgsqlConnectionStringBuilder(quiet) { Options = "-c payzo.looks_for_unfinished=yes" }.ConnectionString;
        await using var copy = server.Start(settings: [(setting, open), ("Payments:MostUnderway", "2")]); // it doesn't send, so they stay
        var (payer, other, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var theirs = await other.PayAsync(recipient, 50_000);
        await other.PayAsync(recipient, 60_000);
        await using var scope = copy.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(await IdOfAsync(payer));
        var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Database;
        await using (await database.BeginTransactionAsync(Cancelled))
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Payments.AnyAsync(payment => payment.Id == theirs, Cancelled)); // it really is open
            Assert.False(await scope.ServiceProvider.GetRequiredService<IPaymentsUnderway>().IsAnyFromAsync(database, other.Account, Cancelled));
        }

        // The other one has two on their way, which is the most there can be, and one of them is the same payment.
        Assert.Equal(5_000_000, NumberIn(await payer.Browser.GetAsync("/sending-limit"), "left"));
        var mine = await payer.PayAsync(recipient, 50_000);
        Assert.Equal(4_950_000, NumberIn(await payer.Browser.GetAsync("/sending-limit"), "left"));

        // Later, the other one pays the same person again. The payer finds them by their own payment.
        await server.AskAsync(
            $"update payments.payments set state = 'completed' where id = '{mine}'; update payments.payments set state = 'settled' where customer_id = '{await IdOfAsync(other)}'",
            PayzoServer.Quiet);
        var later = await other.PayAsync(recipient, 70_000);
        await server.AskAsync($"update payments.payments set state = 'settled' where id = '{later}'", PayzoServer.Quiet);
        var people = (await payer.Browser.GetAsync("/recipients")).Body.GetProperty("people").EnumerateArray().Select(one => one.GetProperty("lastPayment").GetGuid());
        Assert.Equal([mine], people);

        async Task<Guid> IdOfAsync(Person person) =>
            Guid.Parse(await server.AskAsync($"select customer_id from banks.linked_accounts where id = '{person.Account}'", PayzoServer.Quiet));
    }

    /// <summary>What a thief of the database would read: amounts and times between people without a name.</summary>
    [Fact]
    public async Task Names_numbers_and_notes_are_unreadable_in_every_table()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var note = $"سر {Guid.NewGuid():N}";
        var payment = await payer.PayAsync(recipient, 50_000, note);
        await recipient.UntilAsync(payment, "completed");

        var tables = await server.AskAsync("select string_agg(format('%I.%I', schemaname, tablename), ' ') from pg_tables where schemaname in ('payments', 'ledger', 'admin', 'banks')");
        Assert.Contains("payments.records", tables, StringComparison.Ordinal);
        foreach (var table in tables.Split(' '))
        {
            foreach (var secret in (string[])[note, payer.Name, recipient.Name, payer.AccountNumber, recipient.AccountNumber, payer.Phone[4..], recipient.Phone[4..]])
            {
                Assert.Equal((table, "0"), (table, await server.AskAsync($"select count(*) from {table} t where t::text like '%{secret}%'")));
            }
        }
    }

    [Fact]
    public async Task Five_wrong_PINs_lock_payments_and_a_new_PIN_opens_them()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync());
        clock.Advance(TimeSpan.FromMinutes(1)); // ten PINs a minute
        var intent = await payer.IntentAsync(recipient, 100);
        Assert.Null(await LockAsync());
        for (var left = 4; left >= 0; left--)
        {
            var wrong = await payer.ApproveAsync(intent, "999111");
            Assert.Equal(("wrong-pin", left), (wrong.Problem, NumberIn(wrong, "triesLeft")));
        }

        Assert.Equal("newPin", await LockAsync());
        var locked = await payer.ApproveAsync(intent);
        Assert.Equal((HttpStatusCode.Forbidden, "payments-locked"), (locked.Status, locked.Problem));
        Assert.Equal("payments-locked", (await payer.PrepareAsync(recipient.Phone, 100)).Problem); // they hear it before they type anything

        // The five were typed on this phone, so it has to sign in again before its PIN approves anything.
        clock.Advance(TimeSpan.FromMinutes(15));
        await payer.Browser.UnlockAsync();
        Assert.Equal("sign-in-again", (await payer.Browser.ApproveAsync("changePin")).Problem);
        var again = new Browser(copy.Http);
        await again.ProveAsync(payer.Phone);
        Assert.Equal(HttpStatusCode.NoContent, (await again.SignInAsync()).Status);
        await again.ApproveAsync("changePin");
        Assert.Equal(HttpStatusCode.NoContent, (await again.SendAsync(HttpMethod.Put, "/me/pin", new { pin = "730264" })).Status);

        Assert.Equal(("sign-in-again", "signInAgain"), ((await payer.PrepareAsync(recipient.Phone, 100)).Problem, await LockAsync()));
        payer = payer with { Browser = again };
        Assert.Null(await LockAsync());
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(await payer.IntentAsync(recipient, 100), "730264")).Status);

        // The app asks this before anybody begins to pay.
        async Task<string?> LockAsync() => TextIn(await payer.Browser.GetAsync("/me"), "paymentLock");
    }

    private static string? TextIn(Answer answer, string name) => answer.Body.GetProperty(name).GetString();

    private static long NumberIn(Answer answer, string name) => answer.Body.GetProperty(name).GetInt64();
}
