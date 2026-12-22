using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Ledger;
using Payzo.Server.Modules.Ledger.Contracts;

namespace Payzo.Server.Tests.Ledger;

/// <summary>
/// The rules that the database itself keeps, whoever asks: the server's user, and the owner of the tables. No endpoint
/// reads the ledger yet, so these tests look at its tables.
/// </summary>
public sealed class LedgerTests(PayzoServer server)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>What the server signs in as, and who owns the tables.</summary>
    public static TheoryData<string> Users => ["payzo_app", "payzo_owner"];

    [Theory]
    [MemberData(nameof(Users))]
    public async Task The_database_refuses_an_entry_that_does_not_add_up_or_has_not_all_its_lines(string user)
    {
        await using var connection = await OpenAsync(user);

        await AddAsync(Guid.CreateVersion7(), "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)); // a good one
        await RefusesAsync("entry_adds_up", () => AddAsync(Guid.CreateVersion7(), "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 6)));
        await RefusesAsync("entry_adds_up", () => AddAsync(Guid.CreateVersion7(), "sending", 2));
        await RefusesAsync("entry_adds_up", () => AddAsync(Guid.CreateVersion7(), "sending", 3, ("bank/a/pending", -5), ("bank/b/pending", 5)));
        await RefusesAsync("ck_entries_line_count", () => AddAsync(Guid.CreateVersion7(), "sending", 0));
        await RefusesAsync("ck_lines_amount", () => AddAsync(Guid.CreateVersion7(), "sending", 2, ("bank/a/pending", 0), ("bank/b/pending", 0)));
        await RefusesAsync("ck_lines_account", () => AddAsync(Guid.CreateVersion7(), "sending", 2, ("bank/a/pocket", -5), ("bank/b/pending", 5)));
        await RefusesAsync("ck_entries_step", () => AddAsync(Guid.CreateVersion7(), "guessed", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));

        async Task AddAsync(Guid payment, string step, int count, params (string Account, long Amount)[] lines) =>
            await RunAsync(connection, SqlFor(payment, step, count, lines));
    }

    [Theory]
    [MemberData(nameof(Users))]
    public async Task Nobody_adds_a_line_to_an_old_entry(string user)
    {
        await using var connection = await OpenAsync(user);
        var payment = Guid.CreateVersion7();
        await RunAsync(connection, SqlFor(payment, "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));

        // Two that add up to zero, so the sum alone wouldn't show it.
        await RefusesAsync("entry_adds_up", () => RunAsync(connection,
            $"""
            insert into ledger.lines (entry_id, position, account, amount, currency)
            select id, place, account, more.amount, 'SYP' from ledger.entries, (values (3, 'bank/a/final', -7), (4, 'bank/b/final', 7)) as more (place, account, amount)
            where payment_id = '{payment}'
            """));
    }

    [Theory]
    [MemberData(nameof(Users))]
    public async Task A_payment_has_each_step_once_and_one_ending(string user)
    {
        await using var connection = await OpenAsync(user);
        string[] endings = ["completed", "refused", "returned", "stopped"];
        foreach (var (first, second, index) in (IEnumerable<(string, string, string)>)[
            ("sending", "sending", "ix_entries_one_sending"),
            ("settled", "settled", "ix_entries_settled_or_refused"),
            ("settled", "refused", "ix_entries_settled_or_refused"),
            ("refused", "settled", "ix_entries_settled_or_refused"),
            ("arrived", "arrived", "ix_entries_one_arrival"),
            .. from one in endings from other in endings select (one, other, "ix_entries_one_ending")])
        {
            var payment = Guid.CreateVersion7();
            await RunAsync(connection, SqlFor(payment, first, 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                RunAsync(connection, SqlFor(payment, second, 2, ("bank/a/pending", -5), ("bank/b/pending", 5))));
            Assert.Equal((PostgresErrorCodes.UniqueViolation, $"{first}, {second}"), (error.SqlState, $"{first}, {second}"));
            Assert.Contains(error.ConstraintName, (first, second) == ("refused", "refused") ? ["ix_entries_settled_or_refused", index] : (string[])[index]);
        }
    }

    [Theory]
    [MemberData(nameof(Users))]
    public async Task Each_reference_of_a_bank_counts_once(string user)
    {
        await using var connection = await OpenAsync(user);
        var reference = $"{Guid.NewGuid():N}";

        await CameBackAsync("a", reference);
        await CameBackAsync("b", reference); // another bank can have the same one
        await RefusesAsync("ix_entries_bank_bank_reference", () => CameBackAsync("a", reference));
        await RefusesAsync("ck_entries_bank_reference", () => RunAsync(connection, SqlFor(Guid.CreateVersion7(), "came-back", 2, ("bank/a/final", 5), ("bank/b/pending", -5))));

        Task<int> CameBackAsync(string bank, string name) => RunAsync(connection,
            SqlFor(Guid.CreateVersion7(), "came-back", 2, ("bank/a/final", 5), ("bank/b/pending", -5)).Replace("null, null", $"'{bank}', '{name}'", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Users))]
    public async Task Nobody_changes_or_deletes_what_is_written_down(string user)
    {
        await using var connection = await OpenAsync(user);
        await RunAsync(connection, SqlFor(Guid.CreateVersion7(), "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));
        var expected = user == "payzo_app" ? PostgresErrorCodes.InsufficientPrivilege : PostgresErrorCodes.RestrictViolation;

        foreach (var table in (string[])["ledger.entries", "ledger.lines", "admin.audit_records"])
        {
            var column = table == "ledger.lines" ? "account" : table == "ledger.entries" ? "step" : "what";
            foreach (var sql in (string[])[
                $"update {table} set {column} = {column}",
                $"delete from {table}",
                $"delete from {table} where false",
                $"truncate {table} cascade",
                $"merge into {table} t using (select 1) one on true when matched then delete"])
            {
                var error = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, sql));
                Assert.Equal((sql, expected), (sql, error.SqlState));
            }
        }
    }

    [Fact]
    public async Task An_entry_and_its_record_are_saved_together_or_not_at_all()
    {
        var payment = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 500);

        await Assert.ThrowsAsync<InvalidOperationException>(() => WithLedgerAsync(async (ledger, database) =>
        {
            await ledger.AddAsync(database.Database, payment, new LedgerStep.Sending(), AuditActor.Payzo, Cancelled);
            throw new InvalidOperationException("Something after it goes wrong.");
        }));
        Assert.Equal("0 0", await CountAsync());

        await AddAsync(payment, new LedgerStep.Sending());
        Assert.Equal("1 1", await CountAsync());

        await using var scope = server.Services.CreateAsyncScope();
        var outside = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ILedger>()
            .AddAsync(outside.Database, payment, new LedgerStep.Refused(), AuditActor.Payzo, Cancelled));

        Task<string> CountAsync() => server.AskAsync(
            $"select concat_ws(' ', (select count(*) from ledger.entries where payment_id = '{payment.Id}'), (select count(*) from admin.audit_records where payment_id = '{payment.Id}'))");
    }

    [Fact]
    public async Task A_payment_that_becomes_settled_again_is_booked_once()
    {
        var payment = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 500);

        Assert.True(await AddAsync(payment, new LedgerStep.Sending()));
        Assert.True(await AddAsync(payment, new LedgerStep.Settled()));
        Assert.False(await AddAsync(payment, new LedgerStep.Settled()));
        Assert.Equal("sending settled", await server.AskAsync($"select string_agg(step, ' ' order by id) from ledger.entries where payment_id = '{payment.Id}'"));
    }

    /// <summary>
    /// Makes up courses of payments, sensible ones and nonsense, and gives them to the real ledger. After every step it looks
    /// at what has to hold always.
    /// </summary>
    [Fact]
    public async Task Whatever_happens_to_a_payment_its_books_are_right()
    {
        await using var connection = await OpenAsync("payzo_app");
        await Randomly.CheckAsync(
            CourseOfPayment,
            smaller: course => Randomly.WithoutOne(course.Steps).Select(steps => new Course(course.Payment with { Id = Guid.CreateVersion7() }, steps)),
            holds: course => IsRightAsync(course, connection),
            count: 60);
    }

    private async Task IsRightAsync(Course course, NpgsqlConnection connection)
    {
        var money = new Money(course.Payment);
        foreach (var step in course.Steps)
        {
            var isBooked = await TryAddAsync(course.Payment, step);
            Assert.True(isBooked == money.CanBook(step), $"After \"{money.Story}\", {step} was {(isBooked ? "booked" : "refused")}.");
            if (isBooked)
            {
                money.Book(step);
            }

            Assert.Equal(money.Expected, await SumsAsync(connection, course.Payment.Id));
        }

        // Each entry adds up to zero, no two endings, and each has its record with the same lines.
        Assert.NotEqual("False", await AskAsync(
            connection,
            $"""
            select bool_and(e.line_count = l.found and l.total = 0 and coalesce(r.details::jsonb -> 'lines' = l.lines, false))
              and count(*) filter (where step in ('completed', 'refused', 'returned', 'stopped')) <= 1
            from ledger.entries e
            join lateral (select count(*) as found, sum(amount) as total, jsonb_agg(jsonb_build_object('account', account, 'amount', amount) order by position) as lines
              from ledger.lines where entry_id = e.id) l on true
            left join admin.audit_records r on r.ledger_entry_id = e.id
            where e.payment_id = '{course.Payment.Id}'
            """));
    }

    private static readonly Gen<Course> CourseOfPayment =
        from amount in Gen.OneOf(Gen.Choose(1, 300).Select(small => (long)small), Gen.Choose(1, int.MaxValue).Select(large => large * 1_000L))
        from rate in Gen.OneOf(Gen.Constant((int?)null), Gen.Choose(0, 200).Select(rate => (int?)rate))
        from bank in Gen.Elements("a", "b")
        from steps in Gen.ListOf(StepOf(amount), 7)
        select new Course(new(Guid.CreateVersion7(), "a", bank, amount, rate is { } agreed ? new ShopFee(Guid.CreateVersion7(), agreed) : null), [new LedgerStep.Sending(), .. steps]);

    /// <summary>Endings come more often than the rest, because most of what can go wrong comes after one.</summary>
    private static Gen<LedgerStep> StepOf(long amount) =>
        from part in Gen.Choose(0, 110)
        let some = (long)((Int128)amount * part / 100) // sometimes more than there is
        from step in Gen.Elements<LedgerStep>(
            new LedgerStep.Sending(), new LedgerStep.Settled(), new LedgerStep.Settled(), new LedgerStep.Completed(), new LedgerStep.Completed(), new LedgerStep.Refused(),
            new LedgerStep.Returned(), new LedgerStep.Stopped(some), new LedgerStep.Stopped(some), new LedgerStep.Arrived(),
            new LedgerStep.CameBack($"{Guid.NewGuid():N}", Math.Max(1, some), RecipientBankTellsUs: true), new LedgerStep.CameBack($"{Guid.NewGuid():N}", Math.Max(1, some), RecipientBankTellsUs: false),
            new LedgerStep.LeftAgain($"{Guid.NewGuid():N}", Math.Max(1, some)))
        select step;

    private sealed record Course(LedgerPayment Payment, IReadOnlyList<LedgerStep> Steps)
    {
        public override string ToString() => $"{Payment}: {string.Join(", ", Steps)}";
    }

    /// <summary>
    /// Where the money of one payment is, told in the plainest way: how much is at the payer, on its way, at the recipient,
    /// and nowhere. It knows nothing about lines.
    /// </summary>
    private sealed class Money(LedgerPayment payment)
    {
        private readonly List<string> _story = [];
        private (bool Sent, bool Left, bool Over) _is;
        private long _payer, _recipient, _missing, _backButNotConfirmed;

        public string Story => string.Join(", ", _story);

        public bool CanBook(LedgerStep step) => step switch
        {
            LedgerStep.Sending => !_is.Sent,
            LedgerStep.Settled => _is is { Sent: true, Over: false, Left: false },
            LedgerStep.Refused => _is is { Sent: true, Over: false, Left: false },
            LedgerStep.Stopped stopped => _is is { Sent: true, Over: false } && stopped.AmountBack <= payment.Amount,
            LedgerStep.Completed or LedgerStep.Returned => _is is { Sent: true, Over: false },
            LedgerStep.Arrived => _missing > 0,
            LedgerStep.CameBack back => _is.Over && back.Amount <= (_missing > 0 ? _missing : _recipient - _backButNotConfirmed),
            LedgerStep.LeftAgain again => _is.Over && again.Amount <= _backButNotConfirmed,
            _ => false,
        };

        public void Book(LedgerStep step)
        {
            _story.Add(step.Name);
            switch (step)
            {
                case LedgerStep.Sending: _is.Sent = true; break;
                case LedgerStep.Settled: _is.Left = true; _payer = -payment.Amount; break;
                case LedgerStep.Refused: _is.Over = true; break;
                case LedgerStep.Completed: _is.Over = true; _payer = -payment.Amount; _recipient = payment.Amount; break;
                case LedgerStep.Returned: _is.Over = true; _payer = 0; break;
                case LedgerStep.Stopped stopped: _is.Over = true; _payer = stopped.AmountBack - payment.Amount; _missing = -_payer; break;
                case LedgerStep.Arrived: _recipient += _missing; _missing = 0; break;
                case LedgerStep.CameBack back when _missing > 0: _payer += back.Amount; _missing -= back.Amount; break;
                case LedgerStep.CameBack { RecipientBankTellsUs: true } back: _payer += back.Amount; _backButNotConfirmed += back.Amount; break;
                case LedgerStep.CameBack back: _payer += back.Amount; _recipient -= back.Amount; break;
                case LedgerStep.LeftAgain again: _recipient -= again.Amount; _backButNotConfirmed -= again.Amount; break;
            }
        }

        /// <summary>All accounts that aren't zero.</summary>
        public string Expected
        {
            get
            {
                var isOnItsWay = _is is { Sent: true, Over: false };
                var fee = payment.Shop is { } shop ? _recipient * shop.Rate / 10_000 : 0;
                (string Account, long Sum)[] all =
                [
                    ($"bank/{payment.PayerBank}/pending", isOnItsWay && !_is.Left ? -payment.Amount : 0),
                    ($"bank/{payment.RecipientBank}/pending", isOnItsWay ? payment.Amount : -_backButNotConfirmed),
                    ($"bank/{payment.PayerBank}/final", _payer),
                    ($"bank/{payment.RecipientBank}/final", _recipient),
                    ($"bank/{payment.PayerBank}/missing", _missing),
                    ($"shop/{payment.Shop?.ShopId}/owed", fee),
                    ("payzo/earned", -fee),
                ];
                return string.Join(' ', all.GroupBy(one => one.Account, one => one.Sum).Where(account => account.Sum() != 0)
                    .OrderBy(account => account.Key, StringComparer.Ordinal).Select(account => $"{account.Key}={account.Sum()}"));
            }
        }
    }

    private static Task<string> SumsAsync(NpgsqlConnection connection, Guid payment) => AskAsync(
        connection,
        $"""
        select string_agg(account || '=' || total, ' ' order by account collate "C") from (
          select account, sum(lines.amount) as total from ledger.lines join ledger.entries on id = entry_id
          where payment_id = '{payment}' group by account having sum(lines.amount) <> 0) sums
        """);

    private async Task<bool> TryAddAsync(LedgerPayment payment, LedgerStep step)
    {
        try
        {
            return await AddAsync(payment, step);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private async Task<bool> AddAsync(LedgerPayment payment, LedgerStep step)
    {
        var isBooked = false;
        await WithLedgerAsync(async (ledger, database) => isBooked = await ledger.AddAsync(database.Database, payment, step, AuditActor.Payzo, Cancelled));
        return isBooked;
    }

    private async Task WithLedgerAsync(Func<ILedger, LedgerDbContext, Task> run)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(Cancelled);
        await run(scope.ServiceProvider.GetRequiredService<ILedger>(), database);
        await transaction.CommitAsync(Cancelled);
    }

    /// <summary>One statement, so it is one transaction.</summary>
    private static string SqlFor(Guid payment, string step, int count, params (string Account, long Amount)[] lines)
    {
        var id = Guid.CreateVersion7();
        var values = string.Join(", ", lines.Select((line, i) => $"('{id}', {i + 1}, '{line.Account}', {line.Amount}, 'SYP')"));
        var entry = $"insert into ledger.entries values ('{id}', '{payment}', '{step}', 5, {count}, null, null, now())";
        return lines is [] ? entry : $"{entry}; insert into ledger.lines values {values}";
    }

    private static async Task RefusesAsync(string constraint, Func<Task> run) =>
        Assert.Equal(constraint, (await Assert.ThrowsAsync<PostgresException>(run)).ConstraintName);

    private async Task<NpgsqlConnection> OpenAsync(string user)
    {
        var connection = new NpgsqlConnection(user == "payzo_app" ? server.AppDatabase : server.ConnectionOfOwner("payzo"));
        await connection.OpenAsync(Cancelled);
        return connection;
    }

    private static async Task<string> AskAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return $"{await command.ExecuteScalarAsync(Cancelled)}";
    }

    private static async Task<int> RunAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync(Cancelled);
    }
}
