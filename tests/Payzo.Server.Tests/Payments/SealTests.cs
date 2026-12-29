using System.Net;
using System.Text.Json;
using Npgsql;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Somebody can write to the database and doesn't have the server's keys. They want Payzo to send money that nobody has
/// approved, or to send it to themselves.
/// </summary>
public sealed class SealTests(PayzoServer server)
{
    /// <summary>Each value that the person saw or that the bank will hear, changed after the approval.</summary>
    [Theory]
    [InlineData("amount = amount * 10")]
    [InlineData("fee = 1")]
    [InlineData("to_account = (select from_account from payments.payments where id = '{payment}')")]
    [InlineData("to_account = (select to_account from payments.payments where id = '{other}')")]
    [InlineData("from_account = (select from_account from payments.payments where id = '{other}')")]
    [InlineData("to_bank = 'cloud'")]
    [InlineData("from_bank = 'cloud'")]
    [InlineData("recipient_id = customer_id")]
    [InlineData("from_account_id = gen_random_uuid()")]
    [InlineData("approved_at = approved_at + interval '1 minute'")] // it could be sent for longer
    [InlineData("approved_with = 'Passkey'")]
    [InlineData("uetr = gen_random_uuid()")]
    [InlineData("seal = (select seal from payments.payments where id = '{other}')")]
    [InlineData("seal = ''")]
    [InlineData("seal = '0' || substr(seal, 2)")]
    [InlineData("seal = '9' || substr(seal, 2)")] // there is no such version
    [InlineData("note = null")]
    [InlineData("name_is_checked = false")]
    [InlineData("to_account_lookup = 'somebody typed it'")]
    public async Task A_payment_that_somebody_changed_in_the_database_is_not_sent(string change)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient, thief) = (await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (payment, other) = (await payer.PayAsync(recipient, 50_000, "الإيجار"), await payer.PayAsync(thief, 100));

        await stage.AskAsync(
            $"update payments.payments set {change.Replace("{payment}", $"{payment}", StringComparison.Ordinal).Replace("{other}", $"{other}", StringComparison.Ordinal)} where id = '{payment}'");

        // It stays as it is, whatever time passes. Nobody sends it, and nobody believes anything about it.
        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Equal("sending", await stage.TurnAsync(payment, TimeSpan.FromDays(1)));
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Empty(stage.Messenger.AllQuestions);
        Assert.Equal("BadSeal", await stage.ReportsAsync(payment));
        Assert.Single(stage.Log.All, line => line == $"Payment {payment} needs people to look at it: BadSeal.");
        Assert.Equal(25_000_000, await server.MoneyAsync(payer));

        // The one beside it is all right.
        Assert.Equal(25_000_000, await server.MoneyAsync(thief));
    }

    /// <summary>
    /// Whoever owns the tables does it properly: a payment made from a real one, with its step, its entry in the ledger and its
    /// record in the audit log. Everything in it was sealed once, only not as this payment.
    /// </summary>
    [Fact]
    public async Task A_payment_that_somebody_planted_with_everything_that_belongs_to_it_is_not_sent()
    {
        await using var stage = Stage.Build(server);
        var (payer, thief) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var real = await payer.PayAsync(thief, 50_000);
        Assert.Equal("completed", await stage.TurnAsync(real));
        var intent = await payer.IntentAsync(thief, 50_000);
        var (planted, entry) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await using (var connection = new NpgsqlConnection(server.ConnectionOfOwner(PayzoServer.Quiet)))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            // The policies hold for the owner too, until the owner switches that off.
            await using var plant = new NpgsqlCommand(
                $"""
                begin;
                alter table payments.payments no force row level security;
                alter table payments.steps no force row level security;
                create temporary table copy on commit drop as select * from payments.payments where id = '{real}';
                update copy set id = '{planted}', intent_id = '{intent}', uetr = gen_random_uuid(), state = 'sending', sent_at = null, heard_at = null, left_at = null, next_at = approved_at;
                insert into payments.payments select * from copy;
                insert into payments.steps (id, payment_id, customer_id, state, at) select gen_random_uuid(), id, customer_id, 'sending', approved_at from copy;
                insert into ledger.entries (id, payment_id, step, amount, line_count, at) select '{entry}', id, 'sending', amount, 2, approved_at from copy;
                insert into ledger.lines values ('{entry}', 1, 'bank/jasmine/pending', -50000, 'SYP'), ('{entry}', 2, 'bank/jasmine/pending', 50000, 'SYP');
                insert into admin.audit_records (id, at, who, what, payment_id, details) select gen_random_uuid(), at, who, what, '{planted}', details from admin.audit_records where payment_id = '{real}' and what = 'payment-approved';
                alter table payments.payments force row level security;
                alter table payments.steps force row level security;
                commit
                """, connection);
            await plant.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(["sending: bank/jasmine/pending -50000, bank/jasmine/pending +50000"], await stage.LedgerAsync(planted)); // it is all there
        var orders = stage.Messenger.AllOrders.Length;
        Assert.Equal("sending", await stage.TurnAsync(planted));

        Assert.Equal(orders, stage.Messenger.AllOrders.Length);
        Assert.Equal("BadSeal", await stage.ReportsAsync(planted));
        Assert.Equal(24_950_000, await server.MoneyAsync(payer)); // only the real one
    }

    /// <summary>
    /// What goes to a bank is a <see cref="PaymentOrder"/>, and whoever could make one could send any payment. So there is only one
    /// way to it: through <see cref="Seals"/>, which checks the seal, or puts it on after an approval.
    /// </summary>
    [Fact]
    public void Only_a_payment_with_a_good_seal_becomes_an_order_for_a_bank()
    {
        Assert.Equal([nameof(OpenPayment)], ServerCode.MakersOf<PaymentOrder>());
        Assert.Equal([nameof(Seals)], ServerCode.MakersOf<OpenPayment>());
        Assert.Equal([nameof(Seals)], ServerCode.MakersOf<OpenIntent>());
        Assert.Equal([nameof(Seals)], ServerCode.MakersOf<OpenRecord>());
    }

    /// <summary>
    /// A release puts something more under the seal. Payments that were on their way at that moment have the old one, and still go
    /// on. Each new one gets the new seal, and nobody can give a payment another version than the one that it was sealed with.
    /// </summary>
    [Fact]
    public async Task A_seal_from_before_a_release_is_still_good()
    {
        await using var before = Stage.Build(server);
        var (payer, recipient) = (await before.NewPersonAsync(), await before.NewPersonAsync());
        var (old, forged) = (await payer.PayAsync(recipient, 100), await payer.PayAsync(recipient, 200));
        var rules = SealVersions.Now.Payments;
        var next = rules.Versions.Count + 1;
        await before.AskAsync($"update payments.payments set seal = '{next}' || substr(seal, 2) where id = '{forged}'");

        await using var after = Stage.Build(server, versions: SealVersions.Now with { Payments = rules with { Writes = next, Versions = [.. rules.Versions, open => [.. rules.Versions[^1](open), "something new"]] } });
        var added = await (payer with { Browser = payer.Browser.Copy(after.Http) }).PayAsync(recipient, 300);

        Assert.Equal(("1", $"{next}"), (await VersionAsync(old), await VersionAsync(added)));
        Assert.Equal(("completed", "completed", "sending"), (await after.TurnAsync(old), await after.TurnAsync(added), await after.TurnAsync(forged)));
        Assert.Equal("BadSeal", await after.ReportsAsync(forged));

        Task<string> VersionAsync(Guid payment) => after.AskAsync($"select split_part(seal, '.', 1) from payments.payments where id = '{payment}'");
    }

    /// <summary>
    /// A release goes out copy by copy, so for a while the one before it runs beside it. Whatever one of them seals, the other one has
    /// to be able to read, or it calls the payment a forgery. So a new version comes with two releases: the first only reads it,
    /// and the second writes it.
    /// </summary>
    [Fact]
    public async Task While_a_release_goes_out_the_old_copies_and_the_new_ones_read_each_others_seals()
    {
        var rules = SealVersions.Now.Payments;
        var reads = rules with { Versions = [.. rules.Versions, open => [.. rules.Versions[^1](open), "something new"]] };
        SealVersions[] releases = [SealVersions.Now, SealVersions.Now with { Payments = reads }, SealVersions.Now with { Payments = reads with { Writes = reads.Versions.Count } }];
        foreach (var (before, after) in releases.Zip(releases.Skip(1)))
        {
            await using var old = Stage.Build(server, versions: before);
            var (payer, recipient) = (await old.NewPersonAsync(), await old.NewPersonAsync());
            await using var added = Stage.Build(server, versions: after);
            old.Clock.SetUtcNow(added.Clock.GetUtcNow());
            var (byOld, byNew) = (await payer.PayAsync(recipient, 100), await (payer with { Browser = payer.Browser.Copy(added.Http) }).PayAsync(recipient, 200));

            Assert.Equal(("completed", "completed"), (await added.TurnAsync(byOld), await old.TurnAsync(byNew)));
        }

        // Whatever a server writes it can read itself.
        var now = SealVersions.Now;
        Assert.All(
            ((int Writes, int Reads)[])[(now.Intents.Writes, now.Intents.Versions.Count), (now.Payments.Writes, now.Payments.Versions.Count), (now.Records.Writes, now.Records.Versions.Count)],
            version => Assert.InRange(version.Writes, 1, version.Reads));
    }

    /// <summary>
    /// Somebody puts themselves into an old payment to a friend. Whoever pays that friend again would send them the money, with the
    /// friend's name in the list of people paid before.
    /// </summary>
    [Fact]
    public async Task Nobody_gets_the_next_payment_by_changing_an_old_one()
    {
        await using var stage = Stage.Build(server);
        var (payer, friend, thief) = (await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var old = await payer.PayAsync(friend, 100);
        Assert.Equal("completed", await stage.TurnAsync(old));
        Assert.Equal(HttpStatusCode.Created, (await payer.PrepareAgainAsync(old, 200)).Status);

        await stage.AskAsync($"update payments.payments set recipient_id = '{await stage.IdOfAsync(thief)}' where id = '{old}'");

        var refused = await payer.PrepareAgainAsync(old, 200);
        Assert.Equal((HttpStatusCode.NotFound, "unknown-payment"), (refused.Status, refused.Problem));
        Assert.Equal("BadSeal", await stage.ReportsAsync(old));
    }

    /// <summary>What people read about a payment can be changed too. Then they read nothing about it, and the operator hears of it.</summary>
    [Theory]
    [InlineData("amount = 90000000")]
    [InlineData("fee = 1")]
    [InlineData("note = null")]
    [InlineData("is_incoming = not is_incoming")]
    [InlineData("bank = 'cloud'")]
    [InlineData("approved_at = approved_at - interval '1 day'")]
    [InlineData("payment_id = gen_random_uuid()")]
    [InlineData("payer_id = customer_id")]
    [InlineData("to_bank = 'cloud'")]
    [InlineData("to_account_ending = account_ending")]
    [InlineData("name_is_checked = false")]
    [InlineData("seal = (select seal from payments.records where payment_id = '{other}' limit 1)")]
    public async Task What_somebody_changed_in_a_record_nobody_reads(string change)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (payment, other) = (await payer.PayAsync(recipient, 100, "العشاء"), await payer.PayAsync(recipient, 200));
        await stage.TurnAsync(payment);
        await stage.TurnAsync(other);
        await stage.AskAsync(
            $"update payments.records set {change.Replace("{other}", $"{other}", StringComparison.Ordinal)} where payment_id = '{payment}' and customer_id = '{await stage.IdOfAsync(recipient)}'");

        Assert.Equal("unknown-payment", await recipient.StateAsync(payment));
        Assert.Equal([other], (await recipient.Browser.GetAsync("/payments")).Body.GetProperty("payments").EnumerateArray().Select(one => one.GetProperty("id").GetGuid()));
        Assert.Contains(stage.Log.All, line => line.StartsWith("What somebody sees of payment", StringComparison.Ordinal));
        Assert.Equal("completed", await payer.StateAsync(payment)); // the other side is as it was
    }

    /// <summary>Somebody writes another payer into a payment, for a receipt that says so. Then there is no name on it, and the operator hears of it.</summary>
    [Theory]
    [InlineData("payer_name = (select payer_name from payments.payments where id = '{other}')")]
    [InlineData("amount = 1")]
    public async Task Nobody_reads_the_name_of_the_payer_in_a_payment_that_somebody_changed(string change)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient, thief) = (await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (payment, other) = (await payer.PayAsync(recipient, 100), await thief.PayAsync(recipient, 200));
        await stage.TurnAsync(payment);
        Assert.Equal(payer.Name, (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("payer").GetString());

        await stage.AskAsync($"update payments.payments set {change.Replace("{other}", $"{other}", StringComparison.Ordinal)} where id = '{payment}'");

        var seen = await payer.Browser.GetAsync($"/payments/{payment}");
        Assert.Equal((HttpStatusCode.OK, JsonValueKind.Null), (seen.Status, seen.Body.GetProperty("payer").ValueKind));
        Assert.Contains(stage.Log.All, line => line.StartsWith($"Payment {payment} has no good seal, so its payer gets no receipt", StringComparison.Ordinal));
        // The recipient's own record says who paid, and nobody has changed that.
        Assert.Equal(payer.Name, (await recipient.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("payer").GetString());
    }

    /// <summary>Somebody deletes the payment itself and leaves what the two people see of it. The page still opens, only without a receipt.</summary>
    [Fact]
    public async Task A_payment_that_somebody_deleted_in_the_database_has_no_receipt_and_the_operator_hears_of_it()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 100);
        await stage.TurnAsync(payment);

        await stage.AskAsync($"set session_replication_role = replica; delete from payments.payments where id = '{payment}'");

        var seen = await payer.Browser.GetAsync($"/payments/{payment}");
        Assert.Equal((HttpStatusCode.OK, JsonValueKind.Null), (seen.Status, seen.Body.GetProperty("payer").ValueKind));
        Assert.Equal("completed", seen.Body.GetProperty("state").GetString());
        Assert.Contains(stage.Log.All, line => line.StartsWith($"Payment {payment} is not in the database any more", StringComparison.Ordinal));
    }

    /// <summary>Between seeing and approving, somebody exchanges what the person has seen.</summary>
    [Theory]
    [InlineData("amount = amount * 10")]
    [InlineData("fee = 1")]
    [InlineData("to_account = (select to_account from payments.intents where id = '{other}')")]
    [InlineData("recipient_name = (select recipient_name from payments.intents where id = '{other}')")]
    [InlineData("recipient_id = customer_id")]
    [InlineData("to_bank = 'cloud'")]
    [InlineData("expires_at = expires_at + interval '1 day'")]
    [InlineData("note = null")]
    [InlineData("name_is_checked = false")]
    [InlineData("recipient_id = null, to_account_lookup = 'somebody typed it'")]
    [InlineData("seal = (select seal from payments.intents where id = '{other}')")]
    public async Task An_intent_that_somebody_changed_in_the_database_cannot_be_approved(string change)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient, thief) = (await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (intent, other) = (await payer.IntentAsync(recipient, 50_000, "الإيجار"), await payer.IntentAsync(thief, 100, "شكراً"));
        await stage.AskAsync($"update payments.intents set {change.Replace("{other}", $"{other}", StringComparison.Ordinal)} where id = '{intent}'");

        foreach (var refused in (Answer[])[await payer.ApproveAsync(intent), await payer.Browser.GetAsync($"/payment-intents/{intent}")])
        {
            Assert.Equal((HttpStatusCode.NotFound, "unknown-intent"), (refused.Status, refused.Problem));
        }

        Assert.Equal("0", await stage.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
        Assert.Contains(stage.Log.All, line => line.StartsWith($"The payment intent {intent} has no good seal", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(other)).Status);
    }
}
