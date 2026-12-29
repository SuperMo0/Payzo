using FsCheck;
using FsCheck.Fluent;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Ledger;
using Payzo.Server.Modules.Ledger.Contracts;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What follows from a bank's answer: the table "What the bank must have said" of ADR 0005, and then banks that are as unkind
/// as they may be.
/// </summary>
public sealed class VerdictTests
{
    private const long Amount = 75_000;

    /// <param name="before">How the payment stood. "left" means: checking, after it had been settled.</param>
    /// <param name="code">What the payer's bank says.</param>
    /// <param name="here">Its lines: minus is out, plus is back.</param>
    /// <param name="there">The lines at the recipient's bank, or null if it says nothing.</param>
    [Theory]
    // ACCC, and one line out, of exactly the amount.
    [InlineData("checking", "ACCC", "-75000", null, "Completed", null)]
    [InlineData("sending", "ACCC", "-75000", null, "Completed", null)]
    [InlineData("settled", "ACCC", "-75000", null, "Completed", null)]
    [InlineData("checking", "ACCC", "", null, "Checking", "LinesDoNotFit")]
    [InlineData("checking", "ACCC", "-75000 -75000", null, "Checking", "LinesDoNotFit")]
    [InlineData("checking", "ACCC", "-7500000", null, "Checking", "LinesDoNotFit")]
    [InlineData("checking", "ACCC", "-75000 30000", null, "Completed", null)]
    [InlineData("checking", "ACCC", "-75000 9223372036854775807 9223372036854775807", null, "Completed", null)] // no sum is too much
    // Any but a refusal, one line out, and at the recipient's bank one line in.
    [InlineData("checking", "ACSP", "-75000", "75000", "Completed", null)]
    [InlineData("settled", "ACSC", "-75000", "75000", "Completed", null)]
    [InlineData("checking", "XXXX", "-75000", "75000", "Completed", null)]
    [InlineData("checking", "ACSC", "-75000 30000", "75000 -30000", "Completed", null)]
    [InlineData("checking", "RJCT", "-75000", "75000", "Checking", null)]
    [InlineData("checking", "ACSC", "-75000", "74000", "Settled", null)]
    [InlineData("checking", "ACSP", "-75000", "74000", "Checking", "LinesDoNotFit")]
    [InlineData("checking", "ACSP", "", "75000", "Checking", "LinesDoNotFit")] // the recipient's bank ends nothing alone
    // RJCT or CANC, and no line.
    [InlineData("sending", "RJCT", "", null, "Refused", null)]
    [InlineData("checking", "CANC", "", null, "Refused", null)]
    [InlineData("checking", "RJCT AM05", "", null, "Checking", null)] // that is about a repeat
    [InlineData("checking", "RJCT DU04", "", null, "Checking", null)]
    [InlineData("left", "RJCT", "", null, "Checking", "Contradiction")]
    [InlineData("settled", "RJCT", "", null, "Checking", "Contradiction")]
    // Any, one line out, and all of it back.
    [InlineData("checking", "RJCT", "-75000 75000", null, "Returned", null)]
    [InlineData("settled", "ACSC", "-75000 40000 35000", null, "Returned", null)]
    [InlineData("checking", "XXXX", "-75000 75000", null, "Returned", null)]
    [InlineData("checking", "RJCT", "-75000 74000", null, "Checking", null)] // the rest may still come
    [InlineData("checking", "RJCT", "-75000 40000 40000", null, "Checking", "LinesDoNotFit")]
    [InlineData("checking", "RJCT", "75000", null, "Checking", "LinesDoNotFit")]
    // ACSC, or any but a refusal once it is settled, one line out, and nothing back.
    [InlineData("checking", "ACSC", "-75000", null, "Settled", null)]
    [InlineData("settled", "PDNG", "-75000", null, "Settled", null)] // a code that only passes by changes nothing
    [InlineData("settled", "RJCT AM05", "-75000", null, "Settled", null)]
    [InlineData("settled", "RJCT", "-75000", null, "Checking", null)] // it is on its way back
    [InlineData("left", "ACSC", "-75000", null, "Settled", null)]
    [InlineData("settled", "ACSC", "-75000 74000", null, "Checking", null)]
    [InlineData("checking", "ACSC", "", null, "Checking", null)]
    // Everything else.
    [InlineData("checking", "RCVD", "", null, "Checking", null)]
    [InlineData("checking", "ACSP", "-75000", null, "Checking", null)]
    [InlineData("checking", "BLCK", "-75000", null, "Checking", "Blocked")]
    [InlineData("settled", "BLCK", "-75000", null, "Settled", "Blocked")]
    [InlineData("checking", "XXXX", "", null, "Checking", "UnknownCode")]
    public void The_first_row_of_the_table_that_fits_counts(string before, string code, string here, string? there, string state, string? report)
    {
        var now = before == "left" ? PaymentState.Checking : PaymentStates.Read(before);

        var verdict = Verdict.Of(now, hasLeft: before is "left" or "settled", Amount, Says(code, LinesOf(here)), there is null ? null : LinesOf(there));

        Assert.Equal((state, report), (verdict.State.ToString(), verdict.Report?.ToString()));
    }

    /// <summary>
    /// A bank is asked once more about a payment that has ended. What contradicts the ending is for people, and what goes back after a payment was completed is
    /// for the ledger. The rest is what the ending was booked with.
    /// </summary>
    /// <param name="here">The lines at the payer's bank.</param>
    /// <param name="there">Those at the recipient's. Null if it gave no answer.</param>
    /// <param name="wrong">What is wrong with each of these lines, in the same order, or whether it goes back.</param>
    [Theory]
    [InlineData("completed", "-75000", "75000", "- -")]
    [InlineData("completed", "-75000", null, "-")]
    [InlineData("completed", "-75000 30000 10000", "75000 -40000", "- back back - back")]
    [InlineData("completed", "-75000 80000", null, "- back")] // that this is too much, only the ledger says
    [InlineData("completed", "30000", "-30000", "back back")] // a bank can forget the first line
    [InlineData("completed", "-75000 -75000 75000", "75000", "Contradiction Contradiction back -")] // it isn't booked, because it can be the correction (CanGoBack)
    [InlineData("completed", "-74000 1000", "75000", "Contradiction back -")]
    [InlineData("stopped", "-75000 74000", "", "- CameBackAfterTheEnd")] // #48 books that
    [InlineData("completed", "-75000 -75000", "75000 75000", "Contradiction Contradiction Contradiction Contradiction")] // it moved twice
    [InlineData("completed", "-74000", "", "Contradiction")]
    [InlineData("refused", "", "", "")]
    [InlineData("refused", "-75000", "75000", "Contradiction Contradiction")]
    [InlineData("refused", "-75000 75000", "", "Contradiction Contradiction")] // no money ever left, the person has read
    [InlineData("returned", "-75000 75000", "", "- -")]
    [InlineData("returned", "-75000 75000", "75000 -75000", "- - - -")] // it was there for a while
    [InlineData("returned", "-75000 75000", "75000", "- - Contradiction")]
    [InlineData("returned", "-75000", "", "Contradiction")]
    public void After_the_end_people_hear_of_every_line_that_should_not_be_there(string ending, string here, string? there, string wrong)
    {
        var lines = AfterTheEnd.Of(PaymentStates.Read(ending), Amount, LinesOf(here), there is null ? null : LinesOf(there));

        Assert.Equal(wrong, string.Join(' ', lines.Select(line => line.GoesBack ? "back" : line.Report?.ToString() ?? "-")));
    }

    /// <summary>
    /// The banks from which ADR 0005 was worked out: they confirm late, refuse and pay all the same, send back in parts, get
    /// stuck, and hide how it stands behind a refused repeat. Payzo asks whenever it likes, or hardly ever. Whatever it says is
    /// true at that moment, an ending never has to be taken back, and the books are right after every step.
    /// </summary>
    [Fact]
    public Task Whenever_Payzo_asks_an_unkind_bank_what_it_says_is_true() => Randomly.CheckAsync(
        Courses,
        smaller: course => Randomly.WithoutOne(course.Asks).Select(asks => course with { Asks = asks }),
        holds: course =>
        {
            IsTrueAlways(course);
            return Task.CompletedTask;
        },
        count: 2_000);

    /// <summary>
    /// "The same messages in another order give the same ending": however often somebody has looked before, after the last
    /// event the payment stands the same. If that is an ending, the sums in the ledger are the same too. As long as it has none,
    /// they say what we know, and whoever has asked before can know that the money has left.
    /// </summary>
    [Fact]
    public Task However_often_Payzo_has_asked_before_it_ends_the_same() => Randomly.CheckAsync(
        Courses,
        smaller: course => Randomly.WithoutOne(course.Asks).Select(asks => course with { Asks = asks }),
        holds: course =>
        {
            var last = new Ask(course.Bank.Events.Length, IsHidden: false);
            var (often, once) = (Follow(course with { Asks = [.. course.Asks, last] }), Follow(course with { Asks = [last] }));
            Assert.Equal(once.State, often.State);
            Assert.True(!once.State.IsEnding() || once.Sums == often.Sums, $"Asked once, the books say {once.Sums}, and asked often {often.Sums}.");
            return Task.CompletedTask;
        },
        count: 2_000);

    /// <summary>What happens at the banks, one after the other.</summary>
    /// <param name="Status">What the payer's bank says from now on. Null if that doesn't change.</param>
    /// <param name="Line">What the payer's bank books: minus is out.</param>
    /// <param name="There">What the recipient's bank books.</param>
    private sealed record Event(string? Status, long Line = 0, long There = 0);

    private sealed record UnkindBank(string Name, params Event[] Events);

    private static readonly UnkindBank[] Banks =
    [
        new("arrives", new("ACSC", -Amount), new("ACCC", There: Amount)),
        new("confirmed, booked later", new("ACSP"), new("ACCC", There: Amount), new(null, -Amount)),
        new("refused", new("RCVD"), new("RJCT")),
        new("cancelled", new Event("CANC")),
        new("left, refused, back", new("ACSC", -Amount), new("RJCT"), new(null, Amount)),
        new("left, back, refused", new("ACSC", -Amount), new(null, Amount), new("RJCT")),
        new("back in two parts", new("ACSC", -Amount), new("RJCT"), new(null, 40_000), new(null, 35_000)),
        new("only a part back", new("ACSC", -Amount), new("RJCT"), new(null, 74_000)),
        new("blocked", new("ACWP", -Amount), new("BLCK")),
        new("blocked, then arrives", new("ACWP", -Amount), new("BLCK"), new("ACCC", There: Amount)),
        new("blocked, then back", new("ACWP", -Amount), new("BLCK"), new("RJCT"), new(null, Amount)),
        new("settled, never more", new("ACSP"), new("ACSC", -Amount)),
        new("settles, arrives", new("ACSP"), new("ACSC", -Amount), new(null, There: Amount)),
        new("settles, passing codes", new("ACSC", -Amount), new("PDNG"), new("ACSC"), new(null, There: Amount)),
        new("settles, comes back", new("ACSC", -Amount), new(null, Amount)),
        new("settles, refused, back", new("ACSC", -Amount), new("RJCT"), new(null, Amount)),
        // A bank's mistake: nothing may be called finished that isn't.
        new("! 100 times too much", new Event("ACCC", -100 * Amount, 100 * Amount)),
        new("! a fee, not marked", new("ACSC", -Amount - 500), new(null, There: Amount)),
        new("! nothing was booked", new Event("ACCC")),
        new("! less arrives", new("ACSC", -Amount), new(null, There: 74_000)),
        new("! arrives, never left", new("ACSP"), new(null, There: Amount)),
    ];

    /// <param name="After">How many events have happened by then.</param>
    /// <param name="IsHidden">Whether the bank answers with the refusal of a repeat instead of how it stands.</param>
    private sealed record Ask(int After, bool IsHidden);

    /// <param name="BothTell">Whether the recipient's bank can say what arrived. If not, the payer's bank can't know either.</param>
    private sealed record Course(UnkindBank Bank, bool BothTell, IReadOnlyList<Ask> Asks)
    {
        public override string ToString() => $"{Bank.Name}, {(BothTell ? "both banks tell" : "the recipient's bank tells nothing")}, asked after {string.Join(", ", Asks.Select(ask => $"{ask.After}{(ask.IsHidden ? " (hidden)" : "")}"))}";
    }

    private static readonly Gen<Course> Courses =
        from bank in Gen.Elements(Banks)
        from bothTell in Gen.Elements(true, false)
        from asks in Gen.ListOf(from after in Gen.Choose(0, bank.Events.Length) from hidden in Gen.Frequency((3, Gen.Constant(false)), (1, Gen.Constant(true))) select new Ask(after, hidden))
        select new Course(bank, bothTell, [.. asks.OrderBy(ask => ask.After)]);

    private static void IsTrueAlways(Course course)
    {
        foreach (var count in Enumerable.Range(1, course.Asks.Count))
        {
            var seen = Follow(course with { Asks = [.. course.Asks.Take(count)] });
            // An ending was true when it was said, and has to stay true whatever comes later. Only money that comes back after
            // the end changes the sums, and that is a record of its own.
            var past = course.Bank.Events.Take(seen.EndedAfter ?? course.Asks[count - 1].After).ToList();
            var (left, back, arrived) = (-past.Where(one => one.Line < 0).Sum(one => one.Line), past.Where(one => one.Line > 0).Sum(one => one.Line), past.Sum(one => one.There));
            var isRight = seen.State switch
            {
                PaymentState.Completed => left == Amount && arrived == Amount,
                PaymentState.Refused => course.Bank.Events.All(one => one.Line == 0 && one.There == 0),
                PaymentState.Returned => left == Amount && back == Amount,
                PaymentState.Settled => left == Amount && back == 0,
                _ => true,
            };
            Assert.True(isRight, $"Payzo says {seen.State}. By then {left} had left, {back} had come back and {arrived} had arrived.");
            Assert.Equal(ExpectedSums(seen.State, seen.HasLeft), seen.Sums);
        }
    }

    private sealed record Followed(PaymentState State, bool HasLeft, int? EndedAfter, string Sums);

    /// <summary>Asks as the course says, and writes each step into the ledger's own books.</summary>
    private static Followed Follow(Course course)
    {
        var payment = new LedgerPayment(Guid.Empty, "a", "b", Amount);
        var (state, hasLeft, entries, lines) = (PaymentState.Sending, false, new List<PastEntry>(), new List<LedgerLine>());
        int? endedAfter = null;
        Book(new LedgerStep.Sending());
        foreach (var ask in course.Asks.TakeWhile(_ => !state.IsEnding()))
        {
            var past = course.Bank.Events.Take(ask.After).ToList();
            var code = ask.IsHidden ? "RJCT AM05" : past.LastOrDefault(one => one.Status is not null)?.Status ?? "RCVD";
            var here = past.Where(one => one.Line != 0).Select(one => new LineAtBank($"{one.Line}", one.Line)).ToList();
            var there = past.Where(one => one.There != 0).Select(one => new LineAtBank($"{one.There}", one.There)).ToList();
            var verdict = Verdict.Of(state, hasLeft, Amount, Says(code, here, course.BothTell), course.BothTell ? there : null);
            if (verdict.State == state || (verdict.State == PaymentState.Checking && state == PaymentState.Sending))
            {
                continue;
            }

            LedgerStep? step = verdict.State switch
            {
                PaymentState.Settled when !hasLeft => new LedgerStep.Settled(),
                PaymentState.Completed => new LedgerStep.Completed(),
                PaymentState.Refused => new LedgerStep.Refused(),
                PaymentState.Returned => new LedgerStep.Returned(),
                _ => null,
            };
            if (step is not null)
            {
                Book(step);
            }

            hasLeft |= verdict.State == PaymentState.Settled;
            state = verdict.State;
            endedAfter = state.IsEnding() ? ask.After : null;
        }

        return new(state == PaymentState.Sending ? PaymentState.Checking : state, hasLeft, endedAfter, SumsOf(lines));

        void Book(LedgerStep step)
        {
            var written = EntryLines.Of(payment, step, SoFar.Of(payment, entries)); // it refuses a step that can't come now
            Assert.Equal(0, written.Sum(line => line.Amount));
            lines.AddRange(written);
            entries.Add(new(entries.Count + 1, step.Name, Amount, default));
        }
    }

    private static string ExpectedSums(PaymentState state, bool hasLeft) => state switch
    {
        PaymentState.Completed => "bank/a/final -75000, bank/b/final 75000",
        PaymentState.Refused or PaymentState.Returned => "",
        _ => hasLeft ? "bank/a/final -75000, bank/b/pending 75000" : "bank/a/pending -75000, bank/b/pending 75000",
    };

    private static string SumsOf(IEnumerable<LedgerLine> lines) => string.Join(
        ", ", lines.GroupBy(line => line.Account, line => line.Amount).Where(account => account.Sum() != 0).OrderBy(account => account.Key, StringComparer.Ordinal).Select(account => $"{account.Key} {account.Sum()}"));

    private static PaymentAtBank Says(string code, IReadOnlyList<LineAtBank> lines, bool canKnowOfArrival = true)
    {
        var parts = code.Split(' ');
        return new(IsKnown: true, PaymentCodes.Read(parts[0], parts[1..], canKnowOfArrival), PaymentCodes.WhyOf(parts[1..]), code, lines);
    }

    private static List<LineAtBank> LinesOf(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((amount, i) => new LineAtBank($"{i}", long.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)))];
}
