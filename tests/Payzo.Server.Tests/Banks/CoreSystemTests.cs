using BankGateway.CoreSystem;
using Npgsql;
using Payzo.Server.Tests.Accounts;
using TestBank.Core;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// What a gateway can do in the bank's own system, and what it can't even when somebody has taken it over. These tests
/// have in their hands what the gateway has: the adapter, and the adapter's user in the database.
/// </summary>
public sealed class CoreSystemTests(PayzoServer server)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_balance_of_an_account_is_read_only_through_its_link()
    {
        var account = await OpenAsync();

        Assert.Null(await AskAsync(core => core.ReadBalanceAsync(account.Number, Cancelled))); // a number is no link
        Assert.Null(await AskAsync(core => core.ReadBalanceAsync(Guid.NewGuid().ToString(), Cancelled)));
        var link = await LinkAsync(account);
        Assert.Equal(new Balance(250_000m, "SYP"), await AskAsync(core => core.ReadBalanceAsync(link, Cancelled)));
        Assert.Equal((account.Name, account.Number), await AskAsync(async core => await core.FindPersonAsync(link, Cancelled) is { } person ? (person.Name, person.AccountNumber) : default));
        Assert.Null(await server.Bank.AskCoreAsync(core => core.ReadBalanceAsync(link, Cancelled), bank: "cloud"));

        await AskAsync(async core => { await core.EndLinkAsync(link, Cancelled); return true; });
        await AskAsync(async core => { await core.EndLinkAsync(link, Cancelled); return true; }); // does no harm
        Assert.Null(await AskAsync(core => core.ReadBalanceAsync(link, Cancelled)));
        Assert.Null(await AskAsync(core => core.FindPersonAsync(link, Cancelled)));
    }

    /// <summary>For example one that was made before somebody closed the page, and that nobody has ever ended.</summary>
    [Fact]
    public async Task A_link_older_than_a_year_opens_nothing_any_more()
    {
        var account = await OpenAsync();
        var link = await LinkAsync(account);
        await server.AskAsync($"update core.links set made_at = now() - interval '1 year' where id = '{link}'", "test_bank_core");
        Assert.NotNull(await AskAsync(core => core.FindPersonAsync(link, Cancelled)));

        await server.AskAsync($"update core.links set made_at = now() - interval '1 year 2 days' where id = '{link}'", "test_bank_core");

        Assert.Null(await AskAsync(core => core.FindPersonAsync(link, Cancelled)));
        await using var connection = new NpgsqlConnection(server.BankDatabase("test_bank_gateway", "test_bank_core"));
        await connection.OpenAsync(Cancelled);
        await using var look = new NpgsqlCommand($"select (select count(*) from core.links where id = '{link}') + (select count(*) from core.accounts where number = '{account.Number}')", connection);
        Assert.Equal(0L, await look.ExecuteScalarAsync(Cancelled));

        // A new link opens the account again, and not the old one with it.
        var another = await LinkAsync(account);
        Assert.NotNull(await AskAsync(core => core.FindPersonAsync(another, Cancelled)));
        Assert.Null(await AskAsync(core => core.FindPersonAsync(link, Cancelled)));
    }

    /// <summary>Whoever takes over the gateway has its user in the core system's database, and can write their own SQL.</summary>
    [Fact]
    public async Task The_database_itself_keeps_the_gateway_to_linked_accounts()
    {
        var (linked, other) = (await OpenAsync(), await OpenAsync());
        await LinkAsync(linked);
        await using var connection = new NpgsqlConnection(server.BankDatabase("test_bank_gateway", "test_bank_core"));
        await connection.OpenAsync(Cancelled);

        Assert.Equal("1 0", await SqlAsync(
            $"select concat_ws(' ', count(*) filter (where number = '{linked.Number}'), count(*) filter (where number = '{other.Number}')) from core.accounts"));
        Assert.Equal("1 0", await SqlAsync(
            $"select concat_ws(' ', count(*) filter (where to_account = '{linked.Number}'), count(*) filter (where to_account = '{other.Number}')) from core.bookings"));
        Assert.Equal("0", await SqlAsync(
            $"select count(*) from core.people where id not in (select person_id from core.accounts where person_id is not null)"));

        string[] forbidden =
        [
            $"insert into core.links values (gen_random_uuid(), 'jasmine', '{other.Number}', now())",
            "update core.links set account_number = account_number",
            $"insert into core.bookings values (gen_random_uuid(), 'jasmine', 'stolen', '{other.Number}', '{linked.Number}', 5, true, now())",
            $"insert into core.bookings values (gen_random_uuid(), 'jasmine', 'hidden', '{linked.Number}', '{other.Number}', 5, false, now())",
            "update core.bookings set amount = 1",
            "update core.accounts set person_id = null",
            "update core.people set phone_number = ''",
            "alter table core.accounts disable row level security",
        ];
        foreach (var sql in forbidden)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => SqlAsync(sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        async Task<string> SqlAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            return $"{await command.ExecuteScalarAsync(Cancelled)}";
        }
    }

    [Fact]
    public async Task A_payer_sees_whose_account_a_number_is()
    {
        var account = await OpenAsync(); // without a link

        var name = await AskAsync(core => core.FindNameAsync(account.Number, Cancelled));

        Assert.Equal(account.Name, name);
        Assert.Null(await AskAsync(core => core.FindNameAsync("000", Cancelled)));
        Assert.Null(await AskAsync(core => core.FindNameAsync(TestAccounts.TestMoney, Cancelled)));
    }

    [Fact]
    public async Task Money_moves_once_for_each_reference_and_never_more_than_there_is()
    {
        var (payer, payee) = (await OpenAsync(), await OpenAsync());
        var (from, to) = (await LinkAsync(payer), await LinkAsync(payee));
        var order = new BookingOrder($"{Guid.NewGuid():N}", from, payee.Number, 1_250.50m, "SYP");

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AskAsync(core => core.BookAsync(order, Cancelled))));

        Assert.All(answers, answer => Assert.Equal((BookingOutcome.Booked, answers[0].Booking!.LineReference), (answer.Outcome, answer.Booking!.LineReference)));
        Assert.Equal((248_749.50m, 251_250.50m), (await BalanceAsync(from), await BalanceAsync(to)));
        Assert.Equal(answers[0].Booking, await AskAsync(core => core.FindBookingAsync(order.Reference, Cancelled)) is { } found ? found with { BookedAt = answers[0].Booking!.BookedAt } : null);

        Assert.Equal(BookingOutcome.ReferenceTaken, (await AskAsync(core => core.BookAsync(order with { Amount = 1 }, Cancelled))).Outcome);
        Assert.Equal(BookingOutcome.ReferenceTaken, (await AskAsync(core => core.BookAsync(order with { FromLink = to, ToAccount = payer.Number }, Cancelled))).Outcome);
        Assert.Equal(BookingOutcome.UnknownAccount, (await AskAsync(core => core.BookAsync(order with { Reference = "a", ToAccount = "000" }, Cancelled))).Outcome);
        Assert.Equal(BookingOutcome.UnknownAccount, (await AskAsync(core => core.BookAsync(order with { Reference = "b", FromLink = payer.Number }, Cancelled))).Outcome);
        Assert.Equal((248_749.50m, 251_250.50m), (await BalanceAsync(from), await BalanceAsync(to)));

        // Five at the same moment, and there is enough for two.
        var many = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            AskAsync(core => core.BookAsync(order with { Reference = $"{Guid.NewGuid():N}", Amount = 100_000 }, Cancelled))));
        Assert.Equal(2, many.Count(answer => answer.Outcome == BookingOutcome.Booked));
        Assert.Equal(3, many.Count(answer => answer.Outcome == BookingOutcome.NotEnoughMoney));
        Assert.Equal(48_749.50m, await BalanceAsync(from));

        // Payzo can ask again after the link has ended. The money has moved, so "unknown account" would be a lie.
        await AskAsync(async core => { await core.EndLinkAsync(from, Cancelled); return true; });
        var repeated = await AskAsync(core => core.BookAsync(order, Cancelled));
        Assert.Equal((BookingOutcome.Booked, answers[0].Booking!.LineReference), (repeated.Outcome, repeated.Booking!.LineReference));
        Assert.Equal(BookingOutcome.ReferenceTaken, (await AskAsync(core => core.BookAsync(order with { Amount = 1 }, Cancelled))).Outcome);
        Assert.Equal(BookingOutcome.UnknownAccount, (await AskAsync(core => core.BookAsync(order with { Reference = "c" }, Cancelled))).Outcome);
    }

    [Fact]
    public async Task The_list_of_a_day_has_what_the_gateway_booked_on_it_in_Damascus()
    {
        var (payer, payee) = (await OpenAsync(), await OpenAsync());
        var link = await LinkAsync(payer);
        string[] references = [.. Enumerable.Range(0, 3).Select(_ => $"{Guid.NewGuid():N}")];
        foreach (var reference in references)
        {
            await AskAsync(core => core.BookAsync(new(reference, link, payee.Number, 1, "SYP"), Cancelled));
        }

        // One minute before midnight in Damascus, at midnight, and a day later.
        await server.AskAsync($"update core.bookings set booked_at = '2026-06-30T20:59:00Z' where reference = '{references[0]}'", "test_bank_core");
        await server.AskAsync($"update core.bookings set booked_at = '2026-06-30T21:00:00Z' where reference = '{references[1]}'", "test_bank_core");
        await server.AskAsync($"update core.bookings set booked_at = '2026-07-01T21:00:00Z' where reference = '{references[2]}'", "test_bank_core");

        var day = await AskAsync(core => core.ListDayAsync(new DateOnly(2026, 7, 1), Cancelled));

        Assert.Equal([references[1]], day.Where(line => line.FromAccount == payer.Number).Select(line => line.Reference));
        Assert.DoesNotContain(day, line => line.Reference.StartsWith("OPENING", StringComparison.Ordinal));
    }

    private async Task<TestAccount> OpenAsync() =>
        (await server.Bank.AtTheCounterAsync(counter => counter.OpenAsync("jasmine", Browser.NewNumber(), Cancelled)))!;

    private Task<string> LinkAsync(TestAccount account) => server.Bank.AtTheCounterAsync(counter => counter.LinkAsync("jasmine", account.Number, Cancelled));

    private Task<T> AskAsync<T>(Func<ICoreSystem, Task<T>> question) => server.Bank.AskCoreAsync(question);

    private async Task<decimal> BalanceAsync(string link) => (await AskAsync(core => core.ReadBalanceAsync(link, Cancelled)))!.Amount;
}
