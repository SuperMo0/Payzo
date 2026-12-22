using System.Net;
using Mono.Cecil;
using Mono.Cecil.Cil;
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
    public async Task A_payment_that_somebody_changed_in_the_database_is_not_sent(string change)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient, thief) = (await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (payment, other) = (await payer.PayAsync(recipient, 50_000), await payer.PayAsync(thief, 100));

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
        using var assembly = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);

        Assert.Equal([nameof(OpenPayment)], MakersOf(typeof(PaymentOrder)));
        Assert.Equal([nameof(Seals)], MakersOf(typeof(OpenPayment)));
        Assert.Equal([nameof(Seals)], MakersOf(typeof(OpenIntent)));

        // A record can also be copied with changes ("with"), which would be another way.
        string[] MakersOf(Type made) =>
        [
            .. (from type in assembly.MainModule.GetTypes()
                from method in type.Methods
                where method.HasBody
                from instruction in method.Body.Instructions
                where instruction.Operand is MethodReference called && called.DeclaringType.FullName == made.FullName
                    && ((instruction.OpCode == OpCodes.Newobj && !method.Name.StartsWith("<Clone>", StringComparison.Ordinal)) || called.Name == "<Clone>$")
                select Outermost(type).Name).Distinct().Order(StringComparer.Ordinal),
        ];

        static TypeDefinition Outermost(TypeDefinition type) => type.DeclaringType is { } outer ? Outermost(outer) : type;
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
