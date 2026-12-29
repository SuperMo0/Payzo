using System.Data;
using BankGateway.CoreSystem;
using Microsoft.Extensions.Time.Testing;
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

    private const string BookBySql = "insert into core.bookings (id, arrival_id, bank, to_bank, partner, reference, from_account, to_account, amount, is_from_gateway, booked_at)";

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
            $"{BookBySql} values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'jasmine', 'payzo', 'stolen', '{other.Number}', '{linked.Number}', 5, true, now())",
            $"{BookBySql} values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'jasmine', 'payzo', 'hidden', '{linked.Number}', '{other.Number}', 5, false, now())",
            "select * from core.daily_limits",
            "update core.daily_limits set for_account = 1000000000",
            "alter table core.bookings disable trigger keep_to_daily_limit",
            "update core.bookings set amount = 1",
            "update core.accounts set person_id = null",
            "update core.people set phone_number = ''",
            "alter table core.accounts disable row level security",
            "insert into core.returns values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'payzo', 'back', 5, 'AC04', true, now())",
            "update core.returns set amount = 1000000",
            "select * from core.behaviours",
            "insert into core.behaviours values ('jasmine', 'x', 0, null, null, null, true, true)",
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

        var name = await AskAsync(core => core.FindNameAsync("payzo", account.Number, Cancelled));

        Assert.Equal(new(NameOutcome.Told, account.Name), name);
        Assert.Equal(new(NameOutcome.NoSuchAccount), await AskAsync(core => core.FindNameAsync("payzo", "000", Cancelled)));
        Assert.Equal(new(NameOutcome.NoSuchAccount), await AskAsync(core => core.FindNameAsync("payzo", TestAccounts.TestMoney, Cancelled)));
    }

    [Fact]
    public async Task Money_moves_once_for_each_reference_and_never_more_than_there_is()
    {
        var (payer, payee) = (await OpenAsync(), await OpenAsync());
        var (from, to) = (await LinkAsync(payer), await LinkAsync(payee));
        var order = new BookingOrder("payzo", $"{Guid.NewGuid():N}", from, "jasmine", payee.Number, 1_250.50m, "SYP", NotAfter: DateTimeOffset.UtcNow.AddMinutes(5));

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AskAsync(core => core.BookAsync(order, Cancelled))));

        Assert.All(answers, answer => Assert.Equal((BookingOutcome.Booked, answers[0].Booking!.LineReference), (answer.Outcome, answer.Booking!.LineReference)));
        Assert.Equal((248_749.50m, 251_250.50m), (await BalanceAsync(from), await BalanceAsync(to)));
        Assert.Equal(answers[0].Booking, await AskAsync(core => core.FindBookingAsync("payzo", order.Reference, Cancelled)) is { } found ? found with { BookedAt = answers[0].Booking!.BookedAt } : null);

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
    public async Task Money_goes_from_one_bank_to_the_other_and_each_has_a_reference_of_its_own()
    {
        var (payer, payee) = (await OpenAsync(), await OpenAsync("cloud"));
        var (from, to) = (await LinkAsync(payer), await LinkAsync(payee, "cloud"));
        var order = new BookingOrder("payzo", $"{Guid.NewGuid():N}", from, "cloud", payee.Number, 1_250.50m, "SYP", NotAfter: DateTimeOffset.UtcNow.AddMinutes(5));

        var booked = await AskAsync(core => core.BookAsync(order, Cancelled));

        Assert.Equal(BookingOutcome.Booked, booked.Outcome);
        Assert.Equal((248_749.50m, 251_250.50m), (await BalanceAsync(from), await BalanceAsync(to, "cloud")));
        var here = await AskAsync(core => core.FindBookingAsync("payzo", order.Reference, Cancelled));
        var there = await AskAsync(core => core.FindBookingAsync("payzo", order.Reference, Cancelled), "cloud");
        Assert.Equal((booked.Booking!.LineReference, null), (here!.LineReference, here.ArrivalReference));
        Assert.NotNull(there!.ArrivalReference);
        Assert.Null(there.LineReference);
        Assert.NotEqual(here.LineReference, there.ArrivalReference);
        Assert.Equal(BookingOutcome.UnknownAccount, (await AskAsync(core => core.BookAsync(order with { Reference = $"{Guid.NewGuid():N}", ToBank = "jasmine" }, Cancelled))).Outcome);
        Assert.Equal(BookingOutcome.UnknownAccount, (await AskAsync(core => core.BookAsync(order with { Reference = $"{Guid.NewGuid():N}", ToBank = "another" }, Cancelled))).Outcome);
        Assert.Equal(BookingOutcome.ReferenceTaken, (await AskAsync(core => core.BookAsync(order with { ToBank = "jasmine" }, Cancelled))).Outcome);
    }

    /// <summary>An order can wait at the bank, for example behind others from the same account. The partner has given up by then.</summary>
    [Fact]
    public async Task What_ran_out_while_it_waited_is_never_carried_out()
    {
        var (payer, payee) = (await OpenAsync(), await OpenAsync());
        var from = await LinkAsync(payer);
        await using var connection = new NpgsqlConnection(server.BankDatabase("test_bank_core", "test_bank_core"));
        await connection.OpenAsync(Cancelled);
        await using var transaction = await connection.BeginTransactionAsync(Cancelled);
        await using var queue = new NpgsqlCommand($"select pg_advisory_xact_lock(hashtextextended('jasmine/{payer.Number}', 0))", connection);
        await queue.ExecuteNonQueryAsync(Cancelled);

        var order = new BookingOrder("payzo", $"{Guid.NewGuid():N}", from, "jasmine", payee.Number, 100, "SYP", NotAfter: DateTimeOffset.UtcNow.AddSeconds(1));
        var waiting = AskAsync(core => core.BookAsync(order, Cancelled));
        await Task.Delay(TimeSpan.FromSeconds(1.5), Cancelled);
        Assert.False(waiting.IsCompleted);
        await transaction.CommitAsync(Cancelled);

        Assert.Equal(BookingOutcome.TooLate, (await waiting).Outcome);
        Assert.Null(await AskAsync(core => core.FindBookingAsync("payzo", order.Reference, Cancelled)));
        Assert.Equal(250_000m, await BalanceAsync(from));
        Assert.Equal(BookingOutcome.Booked, (await AskAsync(core => core.BookAsync(order with { NotAfter = DateTimeOffset.UtcNow.AddMinutes(5) }, Cancelled))).Outcome);
    }

    /// <summary>
    /// The bank decides how much its gateway can move, and not the gateway: these are its user's own SQL, with a false time.
    /// </summary>
    [Fact]
    public async Task The_bank_has_daily_limits_that_the_gateway_cannot_get_around()
    {
        // A bank of its own, with limits so low that the rest of the tests would meet them.
        var bank = $"small-{Guid.NewGuid():N}";
        await server.AskAsync(
            $"insert into core.accounts (bank, number, opened_at) values ('{bank}', '{TestAccounts.TestMoney}', now()); insert into core.daily_limits values ('{bank}', 1000, 1500)", "test_bank_core");
        var (one, other) = (await OpenAsync(bank), await OpenAsync(bank));
        var (from, fromOther) = (await LinkAsync(one, bank), await LinkAsync(other, bank));

        Assert.Equal(BookingOutcome.OverLimit, await PayAsync(from, 1_000.01m));
        // Ten at the same moment, and there is room for five.
        var many = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PayAsync(from, 200)));
        Assert.Equal((5, 5), (many.Count(outcome => outcome == BookingOutcome.Booked), many.Count(outcome => outcome == BookingOutcome.OverLimit)));
        Assert.Equal(BookingOutcome.OverLimit, await PayAsync(from, 0.01m));
        Assert.Equal(BookingOutcome.OverLimit, await PayAsync(fromOther, 500.01m)); // together it is too much
        Assert.Equal(BookingOutcome.Booked, await PayAsync(fromOther, 500));

        await using var connection = new NpgsqlConnection(server.BankDatabase("test_bank_gateway", "test_bank_core"));
        await connection.OpenAsync(Cancelled);
        foreach (var bookedAt in (string[])["now()", "'2020-01-01'", "'2030-01-01'"])
        {
            await using var steal = new NpgsqlCommand(
                $"{BookBySql} values (gen_random_uuid(), gen_random_uuid(), '{bank}', '{bank}', 'payzo', 'stolen', '{one.Number}', '{other.Number}', 1, true, {bookedAt})", connection);
            Assert.Equal("daily_limit", (await Assert.ThrowsAsync<PostgresException>(() => steal.ExecuteNonQueryAsync(Cancelled))).ConstraintName);
        }

        // The next day in Damascus.
        await server.AskAsync($"update core.bookings set noted_at = date_trunc('day', now() at time zone 'Asia/Damascus') at time zone 'Asia/Damascus' - interval '1 second' where bank = '{bank}'", "test_bank_core");
        Assert.Equal(BookingOutcome.Booked, await PayAsync(from, 1_000));

        async Task<BookingOutcome> PayAsync(string link, decimal amount) => (await AskAsync(
            core => core.BookAsync(new("payzo", $"{Guid.NewGuid():N}", link, bank, link == from ? other.Number : one.Number, amount, "SYP", NotAfter: DateTimeOffset.UtcNow.AddMinutes(5)), Cancelled), bank)).Outcome;
    }

    /// <summary>
    /// Whoever has taken over the gateway chooses how its transactions work. Five of them look at the books, and only then does
    /// each move money. In the stricter kinds, each still sees the books as they were, so the limit can't rely on what it sees.
    /// </summary>
    [Theory]
    [InlineData(IsolationLevel.ReadCommitted, 3)]
    [InlineData(IsolationLevel.RepeatableRead, 1)]
    [InlineData(IsolationLevel.Serializable, 1)]
    public async Task The_daily_limits_hold_in_every_kind_of_transaction(IsolationLevel kind, int booked)
    {
        var bank = $"small-{Guid.NewGuid():N}";
        await server.AskAsync(
            $"insert into core.accounts (bank, number, opened_at) values ('{bank}', '{TestAccounts.TestMoney}', now()); insert into core.daily_limits values ('{bank}', 1000, 1500)", "test_bank_core");
        var (one, other) = (await OpenAsync(bank), await OpenAsync(bank));
        await LinkAsync(one, bank);
        await LinkAsync(other, bank);
        var connections = new List<NpgsqlConnection>();
        var transactions = new List<NpgsqlTransaction>();
        try
        {
            for (var i = 0; i < 5; i++)
            {
                connections.Add(new NpgsqlConnection(server.BankDatabase("test_bank_gateway", "test_bank_core")));
                await connections[i].OpenAsync(Cancelled);
                transactions.Add(await connections[i].BeginTransactionAsync(kind, Cancelled));
                await using var look = new NpgsqlCommand("select count(*) from core.bookings", connections[i]); // from here on, its view is fixed
                await look.ExecuteScalarAsync(Cancelled);
            }

            var outcomes = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => MoveAsync(connections[i], transactions[i], 300)));

            Assert.Equal(booked, outcomes.Count(outcome => outcome == "booked"));
            Assert.All(outcomes, outcome => Assert.Contains(outcome, (string[])["booked", "daily_limit", PostgresErrorCodes.SerializationFailure]));
        }
        finally
        {
            foreach (var connection in connections)
            {
                await connection.DisposeAsync();
            }
        }

        // One after the other they fit again, up to the limit.
        for (var i = booked; i <= 3; i++)
        {
            await using var connection = new NpgsqlConnection(server.BankDatabase("test_bank_gateway", "test_bank_core"));
            await connection.OpenAsync(Cancelled);
            Assert.Equal(i < 3 ? "booked" : "daily_limit", await MoveAsync(connection, await connection.BeginTransactionAsync(kind, Cancelled), 300));
        }

        async Task<string> MoveAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, int amount)
        {
            try
            {
                await using var move = new NpgsqlCommand(
                    $"{BookBySql} values (gen_random_uuid(), gen_random_uuid(), '{bank}', '{bank}', 'payzo', '{Guid.NewGuid():N}', '{one.Number}', '{other.Number}', {amount}, true, now())", connection, transaction);
                await move.ExecuteNonQueryAsync(Cancelled);
                await transaction.CommitAsync(Cancelled);
                return "booked";
            }
            catch (PostgresException error)
            {
                await transaction.RollbackAsync(Cancelled);
                return error.ConstraintName ?? error.SqlState;
            }
        }
    }

    /// <summary>
    /// What came back stands beside the payment, with a reference for each side. Money that never got into the other account was never in its
    /// balance. A day's list has a payment again when something of it comes back.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Money_that_comes_back_is_with_its_payment_and_in_both_balances(bool wasCredited)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds())); // PostgreSQL counts less finely
        await using var bank = server.Bank.Another(clock, settings: server.Bank.ItsName);
        var (payer, payee) = (await OpenAsync(), await OpenAsync("cloud"));
        var (from, to) = (await LinkAsync(payer), await LinkAsync(payee, "cloud"));
        var order = new BookingOrder("payzo", $"{Guid.NewGuid():N}", from, "cloud", payee.Number, 1_000, "SYP", NotAfter: clock.GetUtcNow().AddMinutes(5));
        await bank.AskCoreAsync(core => core.BookAsync(order, Cancelled));
        await server.AskAsync(
            $"insert into core.returns values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'payzo', '{order.Reference}', 1000, 'AC04', {wasCredited}, '{clock.GetUtcNow().AddDays(2):O}')", "test_bank_core");

        // It isn't back yet, and nobody says so.
        var (here, there) = (await FindAsync("jasmine"), await FindAsync("cloud"));
        Assert.Equal((wasCredited, wasCredited, wasCredited), (here.HasArrived, there.HasArrived, there.ArrivalReference is not null));
        Assert.Equal((0, 0), (here.Returns.Count, there.Returns.Count));
        Assert.Equal((249_000m, wasCredited ? 251_000m : 250_000m), (await MoneyAsync(from, "jasmine"), await MoneyAsync(to, "cloud")));

        clock.Advance(TimeSpan.FromDays(2));

        (here, there) = (await FindAsync("jasmine"), await FindAsync("cloud"));
        Assert.Equal((wasCredited, "AC04", 1_000m), (here.HasArrived, Assert.Single(here.Returns).Reason, here.Returns[0].Amount));
        Assert.Equal((true, false), (here.Returns[0].LineReference is not null, here.Returns[0].WithdrawalReference is not null)); // each bank speaks of its own account
        Assert.Equal((false, wasCredited), (Assert.Single(there.Returns).LineReference is not null, there.Returns[0].WithdrawalReference is not null));
        Assert.Equal((250_000m, 250_000m), (await MoneyAsync(from, "jasmine"), await MoneyAsync(to, "cloud")));

        var damascus = TimeSpan.FromHours(3);
        foreach (var (days, isThere) in ((int, bool)[])[(-2, true), (-1, false), (0, true)])
        {
            var day = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(damascus).AddDays(days).DateTime);
            Assert.Equal((days, isThere), (days, (await bank.AskCoreAsync(core => core.ListDayAsync(day, Cancelled))).Any(one => one.Reference == order.Reference)));
        }

        async Task<Booking> FindAsync(string at) => (await bank.AskCoreAsync(core => core.FindBookingAsync("payzo", order.Reference, Cancelled), at))!;

        async Task<decimal> MoneyAsync(string link, string at) => (await bank.AskCoreAsync(core => core.ReadBalanceAsync(link, Cancelled), at))!.Amount;
    }

    [Fact]
    public async Task The_list_of_a_day_has_what_the_gateway_booked_on_it_in_Damascus()
    {
        var (payer, payee) = (await OpenAsync(), await OpenAsync());
        var link = await LinkAsync(payer);
        string[] references = [.. Enumerable.Range(0, 3).Select(_ => $"{Guid.NewGuid():N}")];
        foreach (var reference in references)
        {
            await AskAsync(core => core.BookAsync(new("payzo", reference, link, "jasmine", payee.Number, 1, "SYP", NotAfter: DateTimeOffset.UtcNow.AddMinutes(5)), Cancelled));
        }

        // One minute before midnight in Damascus, at midnight, and a day later.
        await server.AskAsync($"update core.bookings set booked_at = '2026-06-30T20:59:00Z' where reference = '{references[0]}'", "test_bank_core");
        await server.AskAsync($"update core.bookings set booked_at = '2026-06-30T21:00:00Z' where reference = '{references[1]}'", "test_bank_core");
        await server.AskAsync($"update core.bookings set booked_at = '2026-07-01T21:00:00Z' where reference = '{references[2]}'", "test_bank_core");

        var day = await AskAsync(core => core.ListDayAsync(new DateOnly(2026, 7, 1), Cancelled));

        Assert.Equal([references[1]], day.Where(line => line.FromAccount == payer.Number).Select(line => line.Reference));
        Assert.DoesNotContain(day, line => line.Reference.StartsWith("OPENING", StringComparison.Ordinal));
    }

    private async Task<TestAccount> OpenAsync(string bank = "jasmine") =>
        (await server.Bank.AtTheCounterAsync(counter => counter.OpenAsync(bank, Browser.NewNumber(), Cancelled)))!;

    private Task<string> LinkAsync(TestAccount account, string bank = "jasmine") => server.Bank.AtTheCounterAsync(counter => counter.LinkAsync(bank, account.Number, Cancelled));

    private Task<T> AskAsync<T>(Func<ICoreSystem, Task<T>> question, string bank = "jasmine") => server.Bank.AskCoreAsync(question, bank);

    private async Task<decimal> BalanceAsync(string link, string bank = "jasmine") => (await AskAsync(core => core.ReadBalanceAsync(link, Cancelled), bank))!.Amount;
}
