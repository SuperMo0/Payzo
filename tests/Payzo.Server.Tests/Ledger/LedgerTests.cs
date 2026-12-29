using System.Data;
using FsCheck;
using FsCheck.Fluent;
using Microsoft.EntityFrameworkCore;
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
        var begun = Guid.CreateVersion7();
        await AddAsync(begun, "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5));
        await RefusesAsync("ck_entries_step", () => AddAsync(begun, "guessed", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));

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

    /// <summary>
    /// Each entry names the one from which it was worked out, and no two can name the same. So the entries of a payment are one
    /// line, and two steps that didn't know of each other can't both be in it, whoever writes them and however.
    /// </summary>
    [Theory]
    [MemberData(nameof(Users))]
    public async Task Two_entries_never_follow_the_same_one(string user)
    {
        await using var connection = await OpenAsync(user);
        var (payment, other) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await RunAsync(connection, SqlFor(payment, "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));
        await RunAsync(connection, SqlFor(other, "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));
        var last = $"(select max(number) from ledger.entries where payment_id = '{payment}')";
        var settled = SqlFor(payment, "settled", 2, ("bank/a/pending", 5), ("bank/a/final", -5));
        var completed = SqlFor(payment, "completed", 2, ("bank/a/final", -5), ("bank/b/final", 5));
        await RunAsync(connection, settled);

        await RefusesAsync("ix_entries_payment_id_follows", () => RunAsync(connection, completed.Replace(last, last.Replace("max", "min", StringComparison.Ordinal), StringComparison.Ordinal)));
        await RefusesAsync("fk_entries_entries_payment_id_follows", () => RunAsync(connection, completed.Replace(last, last.Replace($"{payment}", $"{other}", StringComparison.Ordinal), StringComparison.Ordinal)));
        await RefusesAsync("ck_entries_follows", () => RunAsync(connection, completed.Replace(last, "null", StringComparison.Ordinal)));
        // SQL can choose the number after all. Then an entry could follow itself, or one that comes later, and stand outside the line.
        var entry = completed.Split(';')[0];
        foreach (var follows in (string[])["{number}", "{number} + 1"])
        {
            var number = $"({last} + 1000000)";
            await RefusesAsync("ck_entries_follows_earlier", () => RunAsync(connection, entry
                .Replace(last, follows.Replace("{number}", number, StringComparison.Ordinal), StringComparison.Ordinal)
                .Replace("insert into ledger.entries (id,", "insert into ledger.entries (number, id,", StringComparison.Ordinal)
                .Replace("values (", $"overriding system value values ({number}, ", StringComparison.Ordinal)));
        }

        await RunAsync(connection, completed);
        Assert.Equal("sending settled completed", await StepsAsync(payment));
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
            if (first != "sending")
            {
                await RunAsync(connection, SqlFor(payment, "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));
            }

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
        await RefusesAsync("ck_entries_bank_reference", async () => await RunAsync(connection, await CameBackSqlAsync()));

        async Task CameBackAsync(string bank, string name) =>
            await RunAsync(connection, (await CameBackSqlAsync()).Replace("null, null", $"'{bank}', '{name}'", StringComparison.Ordinal));

        async Task<string> CameBackSqlAsync()
        {
            var payment = Guid.CreateVersion7();
            await RunAsync(connection, SqlFor(payment, "sending", 2, ("bank/a/pending", -5), ("bank/b/pending", 5)));
            return SqlFor(payment, "came-back", 2, ("bank/a/final", 5), ("bank/b/pending", -5));
        }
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

    /// <summary>Whoever takes over the server could otherwise read there who paid whom, and when. #45 gives its worker the right to.</summary>
    [Fact]
    public async Task The_server_can_add_to_the_audit_log_and_not_read_it()
    {
        await using var connection = await OpenAsync("payzo_app");
        foreach (var sql in (string[])["select * from admin.audit_records", "select count(*) from admin.audit_records", "insert into admin.audit_records select * from admin.audit_records"])
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, sql));
            Assert.Equal((sql, PostgresErrorCodes.InsufficientPrivilege), (sql, error.SqlState));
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
        Assert.Equal("sending settled", await StepsAsync(payment.Id));
    }

    /// <summary>
    /// Two copies of the server have heard from two banks at the same moment. Each has a transaction of its own, and the second
    /// one begins before the first has ended.
    /// </summary>
    /// <param name="hasOldView">
    /// Whether the second transaction still sees everything as it was before (<c>repeatable read</c>). Then waiting doesn't
    /// help, and the database has to refuse it.
    /// </param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_steps_at_the_same_moment_are_never_both_booked(bool hasOldView)
    {
        (LedgerStep First, LedgerStep Second, string Steps, string Sums)[] pairs =
        [
            (new LedgerStep.Settled(), new LedgerStep.Completed(), "settled completed", "bank/a/final=-500 bank/b/final=500"),
            (new LedgerStep.Completed(), new LedgerStep.Settled(), "completed", "bank/a/final=-500 bank/b/final=500"),
            (new LedgerStep.Settled(), new LedgerStep.Returned(), "settled returned", ""),
            (new LedgerStep.Refused(), new LedgerStep.Completed(), "refused", ""),
        ];
        foreach (var (first, second, steps, sums) in pairs)
        {
            var payment = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 500);
            await AddAsync(payment, new LedgerStep.Sending());

            await TogetherAsync(payment, first, second);

            // With the old view, only the first one can be there. Whoever took the second one hears of it, and asks again.
            Assert.Equal(hasOldView ? $"sending {first.Name}" : $"sending {steps}", await StepsAsync(payment.Id));
            if (!hasOldView)
            {
                Assert.Equal(sums, await SumsAsync(payment.Id));
            }
        }

        // After the end, all of it comes back once, and not twice.
        var completed = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 500);
        await AddAsync(completed, new LedgerStep.Sending());
        await AddAsync(completed, new LedgerStep.Completed());
        await TogetherAsync(completed, new LedgerStep.CameBack($"{Guid.NewGuid():N}", 500, RecipientBankTellsUs: false), new LedgerStep.CameBack($"{Guid.NewGuid():N}", 500, RecipientBankTellsUs: false));
        Assert.Equal(("sending completed came-back-whole", ""), (await StepsAsync(completed.Id), await SumsAsync(completed.Id)));

        async Task TogetherAsync(LedgerPayment payment, LedgerStep first, LedgerStep second)
        {
            await using var one = server.Services.CreateAsyncScope();
            var database = one.ServiceProvider.GetRequiredService<LedgerDbContext>();
            await using var transaction = await database.Database.BeginTransactionAsync(Cancelled);
            await one.ServiceProvider.GetRequiredService<ILedger>().AddAsync(database.Database, payment, first, AuditActor.Payzo, Cancelled);

            var other = AlsoAsync();
            await Task.WhenAny(other, Task.Delay(TimeSpan.FromMilliseconds(500), Cancelled)); // it waits, or it would be done by now
            await transaction.CommitAsync(Cancelled);
            await other;

            async Task AlsoAsync()
            {
                await using var two = server.Services.CreateAsyncScope();
                var another = two.ServiceProvider.GetRequiredService<LedgerDbContext>();
                await using var its = await another.Database.BeginTransactionAsync(hasOldView ? IsolationLevel.RepeatableRead : IsolationLevel.ReadCommitted, Cancelled);
                await another.Entries.AnyAsync(Cancelled); // from here on, its view is fixed
                try
                {
                    await two.ServiceProvider.GetRequiredService<ILedger>().AddAsync(another.Database, payment, second, AuditActor.Payzo, Cancelled);
                    await its.CommitAsync(Cancelled);
                }
                catch (InvalidOperationException)
                {
                    // It can't come any more.
                }
                catch (PostgresException error) when (hasOldView && error.SqlState == PostgresErrorCodes.UniqueViolation)
                {
                }
            }
        }
    }

    [Fact]
    public async Task Of_ten_that_come_back_at_once_only_as_much_is_booked_as_there_is()
    {
        var payment = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 500);
        await AddAsync(payment, new LedgerStep.Sending());
        await AddAsync(payment, new LedgerStep.Completed());

        var booked = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => TryAddAsync(payment, new LedgerStep.CameBack($"{Guid.NewGuid():N}", 200, RecipientBankTellsUs: false))));

        Assert.Equal(2, booked.Count(one => one));
        Assert.Equal("bank/a/final=-100 bank/b/final=100", await SumsAsync(payment.Id));
    }

    /// <summary>
    /// Two copies of the server hear the same from both banks at the same moment, and one of them hears of another part too. Each half and each part is booked
    /// once, and each copy knows what it has booked itself, because it tells people of that.
    /// </summary>
    [Fact]
    public async Task What_two_copies_hear_at_the_same_moment_is_booked_by_one_of_them()
    {
        var payment = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 500);
        await AddAsync(payment, new LedgerStep.Sending());
        await AddAsync(payment, new LedgerStep.Completed());
        var (back, away, more) = (
            new LedgerStep.CameBack($"{Guid.NewGuid():N}", 100, RecipientBankTellsUs: true), new LedgerStep.LeftAgain($"{Guid.NewGuid():N}", 100),
            new LedgerStep.CameBack($"{Guid.NewGuid():N}", 300, RecipientBankTellsUs: true));

        var booked = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => AddMovedAsync(payment, i % 2 == 0 ? [away, back] : [back, away, more])));

        Assert.Equal([back, away, more], booked.SelectMany(one => one.Added).OrderBy(move => move == more).ThenBy(move => move == away));
        Assert.All(booked, one => Assert.Empty(one.DoNotFit));
        Assert.Equal("bank/a/final=-100 bank/b/final=400 bank/b/pending=-300", await SumsAsync(payment.Id));
        Assert.NotNull((await AddMovedAsync(payment, [])).WaitsSince); // the other half of the last part is missing, also if nobody shows anything now

        // The half of the payer comes first, in whatever order they are brought.
        var (last, lastAway) = (new LedgerStep.CameBack($"{Guid.NewGuid():N}", 100, RecipientBankTellsUs: true), new LedgerStep.LeftAgain($"{Guid.NewGuid():N}", 400));
        var rest = await AddMovedAsync(payment, [lastAway, last]);
        Assert.Equal([last, lastAway], rest.Added);
        Assert.Equal((0, 0, null), (rest.DoNotFit.Count, rest.TooEarly.Count, rest.WaitsSince));
        Assert.Equal("", await SumsAsync(payment.Id));
    }

    /// <summary>
    /// A reference that this bank has used for something else says nothing that anybody could book: for another payment, another amount, or the other half. And
    /// before a payment has ended, or after it was refused or came back, nothing of it can go back.
    /// </summary>
    [Fact]
    public async Task What_the_books_cannot_say_is_given_back_and_not_booked()
    {
        var (payment, other, open, returned) = (NewPayment("a"), NewPayment("b"), NewPayment("b"), NewPayment("b"));
        foreach (var one in (LedgerPayment[])[payment, other, open, returned])
        {
            await AddAsync(one, new LedgerStep.Sending());
        }

        await AddAsync(payment, new LedgerStep.Completed());
        await AddAsync(other, new LedgerStep.Completed());
        await AddAsync(returned, new LedgerStep.Returned());
        var first = new LedgerStep.CameBack($"{Guid.NewGuid():N}", 100, RecipientBankTellsUs: true);
        Assert.Equal([first], (await AddMovedAsync(payment, [first])).Added);

        foreach (var (where, move) in (IEnumerable<(LedgerPayment, LedgerStep.Moved)>)[
            (payment, first with { Amount = 101 }), (other, first), (payment, new LedgerStep.LeftAgain(first.BankReference, 100)), (payment, Back(401)),
            (payment, new LedgerStep.LeftAgain($"{Guid.NewGuid():N}", 501)), (returned, Back(1)), (open, Back(1))])
        {
            var moved = await AddMovedAsync(where, [move]);
            Assert.Equal((move, 0, 1), (move, moved.Added.Count, moved.DoNotFit.Count));
        }

        // Both banks may have changed what they can say meanwhile. It is the same line all the same.
        var again = await AddMovedAsync(payment, [first with { RecipientBankTellsUs = false }, new LedgerStep.LeftAgain($"{Guid.NewGuid():N}", 101)]);
        Assert.Equal((0, 0, 1), (again.Added.Count, again.DoNotFit.Count, again.TooEarly.Count)); // the second one can still come
        Assert.Equal("sending completed came-back", await StepsAsync(payment.Id));

        static LedgerPayment NewPayment(string recipientBank) => new(Guid.CreateVersion7(), "a", recipientBank, 500);

        static LedgerStep.CameBack Back(long amount) => new($"{Guid.NewGuid():N}", amount, RecipientBankTellsUs: true);
    }

    /// <summary>
    /// The ids begin with a time. Two servers' clocks differ, so an id says nothing about what came first. Here each entry gets
    /// an earlier one than the entry before it.
    /// </summary>
    [Fact]
    public async Task The_order_of_entries_does_not_depend_on_anybodys_clock()
    {
        var payment = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 500);
        await AddAsync(payment, new LedgerStep.Sending());
        await AddAsync(payment, new LedgerStep.Completed());
        await using (var connection = await OpenAsync("payzo_app"))
        {
            var early = SqlFor(payment.Id, "came-back-whole", 2, ("bank/a/final", 500), ("bank/b/final", -500)).Replace("null, null", $"'a', '{Guid.NewGuid():N}'", StringComparison.Ordinal);
            var id = early[(early.IndexOf("values ('", StringComparison.Ordinal) + 9)..][..36];
            await RunAsync(connection, early.Replace(id, $"{Guid.CreateVersion7(DateTimeOffset.UtcNow.AddMinutes(-1))}", StringComparison.Ordinal).Replace("'came-back-whole', 5,", "'came-back-whole', 500,", StringComparison.Ordinal));
        }

        // Read in the order of the ids, it would have come back before it was completed, and then there would still be 500.
        Assert.False(await TryAddAsync(payment, new LedgerStep.CameBack($"{Guid.NewGuid():N}", 500, RecipientBankTellsUs: false)));
        Assert.Equal("sending completed came-back-whole", await StepsAsync(payment.Id));
    }

    /// <summary>
    /// Makes up courses of payments, sensible ones and nonsense, and gives them to the real ledger. After every step it looks
    /// at what has to hold always.
    /// </summary>
    [Fact]
    public async Task Whatever_happens_to_a_payment_its_books_are_right()
    {
        await using var connection = await OpenAsync("payzo_owner"); // the server itself can't read the audit log
        await Randomly.CheckAsync(
            CourseOfPayment,
            smaller: course => Randomly.WithoutOne(course.Steps).Select(steps => new Course(course.Payment with { Id = Guid.CreateVersion7() }, steps)),
            holds: course => IsRightAsync(course, connection),
            count: 60);
    }

    private async Task IsRightAsync(Course course, NpgsqlConnection connection)
    {
        var (money, isOften) = (new Money(course.Payment), false);
        foreach (var step in course.Steps)
        {
            // Every second one the way that the server goes with what two banks show: all of it, and more than once.
            isOften = !isOften;
            var isBooked = step is LedgerStep.Moved move && isOften
                ? (await AddMovedAsync(course.Payment, [move, move])).Added is [_] && (await AddMovedAsync(course.Payment, [move])).Added is []
                : await TryAddAsync(course.Payment, step);
            Assert.True(isBooked == money.CanBook(step), $"After \"{money.Story}\", {step} was {(isBooked ? "booked" : "refused")}.");
            if (isBooked)
            {
                money.Book(step);
            }

            Assert.Equal(money.Expected, await SumsAsync(connection, course.Payment.Id));
        }

        // Each entry says how much it is about.
        Assert.Equal(money.Amounts, await AskAsync(connection, $"select string_agg(step || ' ' || amount, ', ' order by number) from ledger.entries where payment_id = '{course.Payment.Id}'"));

        // Each entry adds up to zero, no two endings, and each has its record with the same lines and the hash of the same
        // reference. Each course begins with an entry, so there is always one.
        Assert.Equal("True", await AskAsync(
            connection,
            $"""
            select bool_and(e.line_count = l.found and l.total = 0 and coalesce(r.details::jsonb -> 'lines' = l.lines, false)
                and r.details::jsonb ->> 'bankReference' is not distinct from encode(sha256((e.bank || '/' || e.bank_reference)::bytea), 'hex'))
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
        private readonly List<long> _amounts = [];
        private (bool Sent, bool Left, bool Over) _is;
        private long _payer, _recipient, _missing, _backButNotConfirmed;

        public string Story => string.Join(", ", _story);

        public string Amounts => string.Join(", ", _story.Zip(_amounts, (step, amount) => $"{step} {amount}"));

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
            _amounts.Add(step switch
            {
                LedgerStep.Stopped stopped => stopped.AmountBack,
                LedgerStep.Arrived => _missing,
                LedgerStep.CameBack back => back.Amount,
                LedgerStep.LeftAgain again => again.Amount,
                _ => payment.Amount,
            });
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

    private Task<string> StepsAsync(Guid payment) => server.AskAsync($"select string_agg(step, ' ' order by number) from ledger.entries where payment_id = '{payment}'");

    private async Task<string> SumsAsync(Guid payment)
    {
        await using var connection = await OpenAsync("payzo_app");
        return await SumsAsync(connection, payment);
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

    private async Task<MovedMoney> AddMovedAsync(LedgerPayment payment, IReadOnlyList<LedgerStep.Moved> moves)
    {
        MovedMoney? moved = null;
        await WithLedgerAsync(async (ledger, database) => moved = await ledger.AddMovedAsync(database.Database, payment, moves, AuditActor.Payzo, Cancelled));
        return moved!;
    }

    private async Task WithLedgerAsync(Func<ILedger, LedgerDbContext, Task> run)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(Cancelled);
        await run(scope.ServiceProvider.GetRequiredService<ILedger>(), database);
        await transaction.CommitAsync(Cancelled);
    }

    /// <summary>One statement, so it is one transaction. It follows the payment's last entry, as the ledger does.</summary>
    private static string SqlFor(Guid payment, string step, int count, params (string Account, long Amount)[] lines)
    {
        var id = Guid.CreateVersion7();
        var values = string.Join(", ", lines.Select((line, i) => $"('{id}', {i + 1}, '{line.Account}', {line.Amount}, 'SYP')"));
        var follows = step == "sending" ? "null" : $"(select max(number) from ledger.entries where payment_id = '{payment}')";
        var entry = $"insert into ledger.entries (id, payment_id, follows, step, amount, line_count, bank, bank_reference, at) values ('{id}', '{payment}', {follows}, '{step}', 5, {count}, null, null, now())";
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
