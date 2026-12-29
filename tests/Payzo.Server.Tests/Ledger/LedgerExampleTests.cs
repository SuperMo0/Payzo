using Payzo.Server.Modules.Ledger;
using Payzo.Server.Modules.Ledger.Contracts;

namespace Payzo.Server.Tests.Ledger;

/// <summary>
/// The examples of ADR 0005, with the same numbers: money that goes from bank A to bank B. Each line says what the page says,
/// so whoever changes one has to change the other.
/// </summary>
public sealed class LedgerExampleTests
{
    private static readonly Guid Shop = Guid.Parse("019b0000-0000-7000-8000-000000000001");

    private const string Owed = "shop/019b0000-0000-7000-8000-000000000001/owed";

    /// <summary>What each payment starts with, and then one row of the page for each step after it.</summary>
    [Fact]
    public void A_shop_gets_its_money_and_owes_the_fee()
    {
        var book = new Book(123_456, rate: 50);

        Assert.Equal(["bank/a/pending -123456", "bank/b/pending +123456"], book.Add(new LedgerStep.Sending()));
        Assert.Equal(
            ["bank/a/pending +123456", "bank/b/pending -123456", "bank/a/final -123456", "bank/b/final +123456", $"{Owed} +617", "payzo/earned -617"],
            book.Add(new LedgerStep.Completed()));
    }

    [Fact]
    public void A_fee_of_nothing_has_no_line()
    {
        var book = new Book(199, rate: 50);
        book.Add(new LedgerStep.Sending());

        Assert.Equal(["bank/a/pending +199", "bank/b/pending -199", "bank/a/final -199", "bank/b/final +199"], book.Add(new LedgerStep.Completed()));
    }

    [Fact]
    public void A_refused_payment_leaves_nothing()
    {
        var book = new Book(50_000);
        book.Add(new LedgerStep.Sending());

        Assert.Equal(["bank/a/pending +50000", "bank/b/pending -50000"], book.Add(new LedgerStep.Refused()));
    }

    [Fact]
    public void Money_that_came_back_is_booked_both_ways()
    {
        var book = new Book(75_000);
        book.Add(new LedgerStep.Sending());

        Assert.Equal(
            ["bank/a/pending +75000", "bank/b/pending -75000", "bank/a/final -75000", "bank/a/final +75000"],
            book.Add(new LedgerStep.Returned()));
    }

    [Fact]
    public void When_only_a_part_came_back_the_rest_is_missing()
    {
        var book = new Book(75_000);
        book.Add(new LedgerStep.Sending());

        Assert.Equal(
            ["bank/a/pending +75000", "bank/b/pending -75000", "bank/a/final -75000", "bank/a/final +74000", "bank/a/missing +1000"],
            book.Add(new LedgerStep.Stopped(74_000)));
    }

    [Fact]
    public void Settled_moves_only_the_half_that_somebody_confirmed()
    {
        var (arrives, comesBack, ends) = (Settled(rate: 50), Settled(), Settled());

        Assert.Equal(["bank/b/pending -75000", "bank/b/final +75000", $"{Owed} +375", "payzo/earned -375"], arrives.Add(new LedgerStep.Completed()));
        Assert.Equal(["bank/b/pending -75000", "bank/a/final +75000"], comesBack.Add(new LedgerStep.Returned()));
        Assert.Equal(["bank/b/pending -75000", "bank/a/final +74000", "bank/a/missing +1000"], ends.Add(new LedgerStep.Stopped(74_000)));

        static Book Settled(int? rate = null)
        {
            var book = new Book(75_000, rate);
            book.Add(new LedgerStep.Sending());
            Assert.Equal(["bank/a/pending +75000", "bank/a/final -75000"], book.Add(new LedgerStep.Settled()));
            return book;
        }
    }

    [Fact]
    public void Money_that_comes_back_after_the_end_waits_for_the_word_of_the_recipients_bank()
    {
        var book = Completed();

        Assert.Equal(["bank/a/final +30000", "bank/b/pending -30000"], book.Add(new LedgerStep.CameBack("A-1", 30_000, RecipientBankTellsUs: true)));
        Assert.Equal(["bank/b/pending +30000", "bank/b/final -30000", $"{Owed} -150", "payzo/earned +150"], book.Add(new LedgerStep.LeftAgain("B-1", 30_000)));
    }

    [Fact]
    public void If_the_recipients_bank_never_tells_us_anything_both_halves_are_booked_at_once()
    {
        var book = Completed();

        Assert.Equal(
            ["bank/a/final +30000", "bank/b/final -30000", $"{Owed} -150", "payzo/earned +150"],
            book.Add(new LedgerStep.CameBack("A-1", 30_000, RecipientBankTellsUs: false)));
    }

    [Fact]
    public void Money_that_arrives_after_the_end_comes_out_of_what_was_missing()
    {
        var book = new Book(75_000, rate: 50);
        book.Add(new LedgerStep.Sending());
        book.Add(new LedgerStep.Stopped(0));

        Assert.Equal(["bank/a/missing -75000", "bank/b/final +75000", $"{Owed} +375", "payzo/earned -375"], book.Add(new LedgerStep.Arrived()));
    }

    /// <summary>After 740.00 of 750.00 came back, only 10.00 can still arrive. The entry has to say so, because nobody can correct it.</summary>
    [Fact]
    public void Only_what_was_still_missing_can_arrive()
    {
        var book = new Book(75_000);
        book.Add(new LedgerStep.Sending());
        book.Add(new LedgerStep.Stopped(74_000));

        Assert.Equal(["bank/a/missing -1000", "bank/b/final +1000"], book.Add(new LedgerStep.Arrived()));
        Assert.Equal(1_000, book.LastAmount);
    }

    [Fact]
    public void Money_that_comes_back_after_it_was_missing_is_no_longer_missing()
    {
        var book = new Book(75_000);
        book.Add(new LedgerStep.Sending());
        book.Add(new LedgerStep.Stopped(74_000));

        Assert.Equal(["bank/a/final +1000", "bank/a/missing -1000"], book.Add(new LedgerStep.CameBack("A-2", 1_000, RecipientBankTellsUs: true)));
    }

    /// <summary>Each of these is a case for staff.</summary>
    [Fact]
    public void Nothing_is_booked_that_cannot_be()
    {
        var completed = Completed();
        completed.Add(new LedgerStep.CameBack("A-1", 100_000, RecipientBankTellsUs: true));
        completed.Refuses(new LedgerStep.CameBack("A-2", 23_457, RecipientBankTellsUs: true)); // one hundredth more than is left
        completed.Refuses(new LedgerStep.LeftAgain("B-1", 100_001));
        foreach (var second in (LedgerStep[])[
            new LedgerStep.Sending(), new LedgerStep.Settled(), new LedgerStep.Completed(), new LedgerStep.Refused(), new LedgerStep.Returned(),
            new LedgerStep.Stopped(0), new LedgerStep.Arrived()])
        {
            completed.Refuses(second);
        }

        var settled = new Book(75_000);
        settled.Refuses(new LedgerStep.Completed()); // before anything was sent
        settled.Add(new LedgerStep.Sending());
        settled.Refuses(new LedgerStep.CameBack("A-3", 1, RecipientBankTellsUs: true)); // before the end
        settled.Refuses(new LedgerStep.Stopped(75_001));
        settled.Add(new LedgerStep.Settled());
        settled.Refuses(new LedgerStep.Refused()); // the money has left
    }

    /// <summary>Between two accounts at one bank, the same account of the ledger stands on both sides.</summary>
    [Fact]
    public void A_payment_within_one_bank_is_booked_like_any_other()
    {
        var book = new Book(75_000, recipientBank: "a");

        Assert.Equal(["bank/a/pending -75000", "bank/a/pending +75000"], book.Add(new LedgerStep.Sending()));
        Assert.Equal(["bank/a/pending +75000", "bank/a/final -75000"], book.Add(new LedgerStep.Settled()));
        Assert.Equal(["bank/a/pending -75000", "bank/a/final +75000"], book.Add(new LedgerStep.Completed()));
    }

    [Theory]
    [InlineData(123_456, 617)] // 617.28
    [InlineData(73_456, 367)] // after a refund of 500.00, so 2.50 is given back
    [InlineData(93_456, 467)] // after 300.00 came back, so 1.50 is
    [InlineData(199, 0)]
    [InlineData(200, 1)]
    [InlineData(0, 0)]
    [InlineData(long.MaxValue, 46_116_860_184_273_879)] // no overflow
    public void The_fee_is_half_a_percent_of_what_the_shop_keeps_rounded_down(long kept, long fee) => Assert.Equal(fee, Fee.Of(kept, rate: 50));

    private static Book Completed()
    {
        var book = new Book(123_456, rate: 50);
        book.Add(new LedgerStep.Sending());
        book.Add(new LedgerStep.Completed());
        return book;
    }

    /// <summary>Money is back at A, in parts of 300 on day 1, 100 on day 3 and 200 on day 5. What B has shown counts for the oldest first.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(299, 1)]
    [InlineData(300, 3)]
    [InlineData(400, 5)]
    [InlineData(599, 5)]
    [InlineData(600, null)]
    public void The_books_say_since_when_money_waits_for_the_other_bank(long left, int? since)
    {
        var payment = new LedgerPayment(Guid.CreateVersion7(), "a", "b", 1_000);
        PastEntry[] entries =
        [
            new(1, "sending", 1_000, On(0)), new(2, "completed", 1_000, On(0)), new(3, "came-back", 300, On(1)), new(4, "came-back", 100, On(3)),
            new(5, "came-back", 200, On(5)), new(6, "left-again", left, On(6)),
        ];

        Assert.Equal(since is { } day ? On(day) : null, SoFar.Of(payment, entries).WaitsSince(entries));

        static DateTimeOffset On(int day) => DateTimeOffset.UnixEpoch.AddDays(day);
    }

    /// <summary>The entries of one payment, one after the other, as the ledger adds them.</summary>
    private sealed class Book(long amount, int? rate = null, string recipientBank = "b")
    {
        private readonly LedgerPayment _payment =
            new(Guid.CreateVersion7(), "a", recipientBank, amount, rate is { } agreed ? new ShopFee(Shop, agreed) : null);

        private readonly List<PastEntry> _entries = [];

        /// <returns>Its lines, such as "bank/a/pending -50000".</returns>
        public string[] Add(LedgerStep step)
        {
            var before = SoFar.Of(_payment, _entries);
            var lines = EntryLines.Of(_payment, step, before);
            Assert.Equal(0, lines.Sum(line => line.Amount));
            _entries.Add(new(_entries.Count + 1, step.Name, EntryLines.AmountOf(_payment, step, before), default));
            return [.. lines.Select(line => $"{line.Account} {line.Amount:+0;-0}")];
        }

        /// <summary>What the last entry says it is about.</summary>
        public long LastAmount => _entries[^1].Amount;

        public void Refuses(LedgerStep step) =>
            Assert.Throws<InvalidOperationException>(() => EntryLines.Of(_payment, step, SoFar.Of(_payment, _entries)));
    }
}
