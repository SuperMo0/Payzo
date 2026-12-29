using System.Net;
using System.Text.Json;
using Npgsql;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// A payment to an account number that somebody has typed (#38). The money goes to that account, whoever has it. If its owner isn't on Payzo, nobody there
/// hears of it and nothing is kept for them. If they are, they see it like every other payment, and the payer never learns that. This release makes no
/// such payments yet, and has to take care of those that the next one makes while both run (<see cref="TypedAccounts"/>).
/// </summary>
public sealed class TypedAccountTests(PayzoServer server)
{
    private const long AllMoney = 25_000_000;

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Money_for_somebody_who_is_not_on_Payzo_arrives_and_nothing_is_kept_for_them()
    {
        await using var stage = Stage.Build(server);
        var (payer, account) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(account, 75_000, "الإيجار");
        await stage.TypeAccountAsync(payment);

        Assert.Equal("completed", await stage.TurnAsync(payment));

        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(account)));
        Assert.Equal(
            [
                "sending: bank/jasmine/pending -75000, bank/cloud/pending +75000",
                "completed: bank/jasmine/pending +75000, bank/cloud/pending -75000, bank/jasmine/final -75000, bank/cloud/final +75000",
            ],
            await stage.LedgerAsync(payment));
        Assert.Equal(("completed", ""), (await payer.StateAsync(payment), await stage.ReportsAsync(payment)));
        Assert.Equal("1", await stage.AskAsync($"select count(*) from payments.records where payment_id = '{payment}'"));
        Assert.Empty(await PaymentsOfAsync(account));
    }

    /// <summary>Whatever becomes of it, the payer reads the same as for every other payment.</summary>
    [Theory]
    [InlineData("refused")]
    [InlineData("returned")]
    [InlineData("settled")]
    public async Task Every_other_way_it_can_go_works_without_a_recipient_too(string end)
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, account) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, end switch { "refused" => new(Refuses: Refusal.UnknownAccount), "returned" => new(GivesBack: new()), _ => new(SaysArrived: false) });
        await stage.TellBankAsync(account, new(SaysArrived: end != "settled"));
        var payment = await payer.PayAsync(account, 75_000);
        await stage.TypeAccountAsync(payment);

        Assert.Equal(end, await stage.TurnAsync(payment));

        Assert.Equal((end, $"sending {end}", ""), (await payer.StateAsync(payment), await stage.StepsAsync(payment), await stage.ReportsAsync(payment)));
        Assert.Equal("1", await stage.AskAsync($"select count(*) from payments.records where payment_id = '{payment}'"));
        Assert.Empty(await PaymentsOfAsync(account));
    }

    /// <summary>Both halves are booked, because the books know banks and not people. Only the payer has a part to read.</summary>
    [Fact]
    public async Task Money_that_comes_back_later_is_booked_whole_and_only_the_payer_reads_it()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, account) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(account, 75_000);
        await stage.TypeAccountAsync(payment);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        await stage.SendBackAsync(payment, 300);

        var told = await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, payment, payer))));
        Assert.Equal(HttpStatusCode.NoContent, told.Status);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));

        Assert.Equal(
            ["came-back: bank/jasmine/final +30000, bank/cloud/pending -30000", "left-again: bank/cloud/pending +30000, bank/cloud/final -30000"],
            (await stage.LedgerAsync(payment))[2..]);
        Assert.Equal(30_000, (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("amountBack").GetInt64());
        Assert.Equal(
            ($"{await stage.IdOfAsync(payer)}", "", ""),
            (await stage.AskAsync($"select string_agg(customer_id::text, ' ') from payments.money_back where payment_id = '{payment}'"), await stage.ReportsAsync(payment), await stage.ReadAsync(payment, "told_at")));
        Assert.Empty(await PaymentsOfAsync(account));
    }

    [Fact]
    public async Task An_owner_who_is_on_Payzo_sees_it_like_every_other_payment()
    {
        await using var stage = Stage.Build(server);
        var (payer, owner) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(owner, 75_000, "الإيجار");
        await stage.TypeAccountAsync(payment, await stage.IdOfAsync(owner));

        Assert.Equal("completed", await stage.TurnAsync(payment));

        var seen = Assert.Single(await PaymentsOfAsync(owner));
        Assert.Equal(
            ("in", "completed", payer.Name, 75_000, "الإيجار", owner.AccountNumber[^4..]),
            (TextOf(seen, "direction"), TextOf(seen, "state"), TextOf(seen, "person"), seen.GetProperty("amount").GetInt64(), TextOf(seen, "note"), TextOf(seen.GetProperty("account"), "ending")));
    }

    /// <summary>
    /// Somebody pays Lama by her phone number, and later an account whose number they typed. It is hers too, and nobody may tell them. So the two have
    /// nothing to do with each other: not among the people paid before, and not when the same amount is paid twice.
    /// </summary>
    [Fact]
    public async Task Nothing_tells_the_payer_that_the_account_belongs_to_somebody_they_know()
    {
        await using var stage = Stage.Build(server);
        var (payer, owner) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var byPhone = await payer.PayAsync(owner, 100);
        Assert.Equal("completed", await stage.TurnAsync(byPhone));
        List<Guid> typed = [];
        var lookup = TypedAccounts.NewLookup();
        foreach (var amount in (int[])[200, 300])
        {
            typed.Add(await payer.PayAsync(owner, amount));
            await stage.TypeAccountAsync(typed[^1], await stage.IdOfAsync(owner), lookup);
            Assert.Equal("completed", await stage.TurnAsync(typed[^1]));
        }

        // The account once, with its last payment, and the person once.
        Assert.Equal(
            [typed[1], byPhone],
            (await payer.Browser.GetAsync("/recipients")).Body.GetProperty("people").EnumerateArray().Select(one => one.GetProperty("lastPayment").GetGuid()));

        // The same amount to the person asks about the person's payment only, and to the account about the account's.
        Assert.Equal(byPhone, await SameAsync(await payer.IntentAsync(owner, 100)));
        Assert.Null(await SameAsync(await payer.IntentAsync(owner, 300)));
        Assert.Equal(typed[1], await SameAsync(await ToAccountAsync(300, lookup)));
        Assert.Null(await SameAsync(await ToAccountAsync(100, lookup)));
        Assert.Null(await SameAsync(await ToAccountAsync(300, TypedAccounts.NewLookup())));

        async Task<Guid> ToAccountAsync(long amount, string whose)
        {
            var intent = await payer.IntentAsync(owner, amount);
            await stage.TypeAccountInIntentAsync(intent, whose);
            return intent;
        }

        async Task<Guid?> SameAsync(Guid intent)
        {
            var same = (await payer.Browser.GetAsync($"/payment-intents/{intent}")).Body.GetProperty("samePayment");
            return same.ValueKind == JsonValueKind.Null ? null : same.GetProperty("payment").GetProperty("id").GetGuid();
        }
    }

    /// <summary>
    /// This release can't pay such an account yet. While the next one goes out, a request can still come here. Then nobody pays, least of all the account
    /// where the owner gets money otherwise, and the app prepares it anew.
    /// </summary>
    [Fact]
    public async Task This_release_pays_no_typed_account_by_itself()
    {
        await using var stage = Stage.Build(server);
        var (payer, owner) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var intent = await payer.IntentAsync(owner, 100);
        await stage.TypeAccountInIntentAsync(intent, TypedAccounts.NewLookup());

        var approved = await payer.ApproveAsync(intent);
        Assert.Equal((HttpStatusCode.Conflict, "intent-over"), (approved.Status, approved.Problem));
        Assert.Equal("0", await stage.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));

        var payment = await payer.PayAsync(owner, 200);
        await stage.TypeAccountAsync(payment, await stage.IdOfAsync(owner));
        Assert.Equal("completed", await stage.TurnAsync(payment));
        var again = await payer.PrepareAgainAsync(payment, 200);
        Assert.Equal((HttpStatusCode.NotFound, "not-on-payzo"), (again.Status, again.Problem));
    }

    /// <summary>What says whom the money is for is under the seal, like everything else.</summary>
    [Theory]
    [InlineData("to_account_lookup = null")]
    [InlineData("to_account_lookup = 'another'")]
    [InlineData("recipient_id = null")]
    [InlineData("recipient_id = customer_id")]
    [InlineData("seal = '2' || substr(seal, 2)")]
    [InlineData("seal = '1' || substr(seal, 2)")]
    public async Task One_that_somebody_changed_in_the_database_is_not_sent(string change)
    {
        await using var stage = Stage.Build(server);
        var (payer, owner) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(owner, 100);
        await stage.TypeAccountAsync(payment, await stage.IdOfAsync(owner));

        await stage.AskAsync($"update payments.payments set {change} where id = '{payment}'");

        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal("BadSeal", await stage.ReportsAsync(payment));
    }

    /// <summary>A mistake of ours can't leave a payment of which nobody knows whom it is for.</summary>
    [Theory]
    [InlineData("payments")]
    [InlineData("intents")]
    public async Task The_database_wants_to_know_whom_each_payment_is_for(string table)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        await payer.PayAsync(recipient, 100);
        var payerId = await stage.IdOfAsync(payer);

        var error = await Assert.ThrowsAsync<PostgresException>(() => stage.AskAsync($"update payments.{table} set recipient_id = null where customer_id = '{payerId}'"));

        Assert.Equal((PostgresErrorCodes.CheckViolation, $"ck_{table}_recipient"), (error.SqlState, error.ConstraintName));
    }

    private static async Task<JsonElement[]> PaymentsOfAsync(Person person)
    {
        var answer = await person.Browser.GetAsync("/payments");
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        return [.. answer.Body.GetProperty("payments").EnumerateArray()];
    }

    private static string? TextOf(JsonElement element, string name) => element.GetProperty(name).GetString();
}
