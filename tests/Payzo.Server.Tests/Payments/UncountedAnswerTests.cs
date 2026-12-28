using System.Security.Cryptography;
using System.Text.Json;
using Payzo.Server.Tests.Banks;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Answers that a bank has really signed, and that don't count all the same. They are its word, so they are kept, with a note for people
/// (docs/adr/0010-kept-messages.md). None of them ends a payment.
/// </summary>
public sealed class UncountedAnswerTests(PayzoServer server)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>Whoever looks into such a payment later (#48) finds the one message that is wrong among all others.</summary>
    [Theory]
    [InlineData("750.00", "751.00", "DoesNotFit", "AnswerDoesNotFit")]
    [InlineData("<TxSts>", "<Nonsense>", "Unreadable", "")]
    public async Task An_answer_that_does_not_count_is_kept_too_with_what_is_wrong_about_it(string right, string wrong, string report, string reported)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Changes = text => text.Replace(right, wrong, StringComparison.Ordinal);

        Assert.Equal("sending", await stage.TurnAsync(payment));

        Assert.Equal(reported, await stage.ReportsAsync(payment));
        var opened = await Task.WhenAll((await KeptAsync(stage, payment)).Select(row => Opened.OfAsync(row)));
        Assert.Equal([(QuestionAnswer, report)], opened.Where(one => one["Reported"] != "no").Select(one => (one["Kind"], one["Reported"])));
        Assert.Contains(wrong, Assert.Single(opened, one => one["Reported"] == report).Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The bank's clock is wrong for a while. What it says about the payment is right, but nobody can tell from it when that was. So it ends
    /// nothing. But it answers our own question, whose number nobody could guess, so the bank does have the payment, and can't deny it later.
    /// </summary>
    [Theory]
    [InlineData(OrderAnswer, -60)]
    [InlineData(QuestionAnswer, -60)]
    [InlineData(QuestionAnswer, 60)]
    public async Task What_a_bank_says_while_its_clock_is_wrong_is_kept_and_shows_only_that_it_has_the_payment(string kind, int minutesOff)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = kind == OrderAnswer ? Messenger.Through : Messenger.AnswerLost;
        stage.Messenger.Questions = kind == OrderAnswer ? Messenger.Lost : Messenger.Through;
        stage.Messenger.OnEnvelopes = (_, claims) => MoveTime(claims, minutesOff);

        Assert.Equal("sending", await stage.TurnAsync(payment));

        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer)); // the bank is right about that
        Assert.Equal((kind, "WrongTime"), Assert.Single(await KindsAsync(stage, payment), one => one.Report != ""));
        var opened = await Opened.OfAsync((await KeptAsync(stage, payment)).Single(row => row.GetProperty("kind").GetString() == kind));
        Assert.Equal((0, "fits"), (opened.ExitCode, opened["Signature"]));
        Assert.Contains("ACCC", opened.Text, StringComparison.Ordinal);

        stage.Messenger.OnEnvelopes = null;
        await ForgetAsync(server, stage, payment);
        Assert.Equal("checking", (await stage.WaitAsync(payment, 30 * Minute))[^1].State);
        Assert.Single(stage.Messenger.AllOrders);
    }

    /// <summary>
    /// It is kept as the bank's word. So the key that checked it has to be in the audit log too, or the bank could say one day that it never had such a
    /// key (BANK-7).
    /// </summary>
    [Fact]
    public async Task The_key_of_an_answer_with_the_wrong_time_is_written_down_too()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_key_with_wrong_time"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.OnEnvelopes = (_, claims) => MoveTime(claims, minutes: -60);
        Assert.Equal("0", await KeysAsync());

        await stage.TurnAsync(payment);

        Assert.Equal((QuestionAnswer, "WrongTime"), (await KindsAsync(stage, payment)).Last(one => one.Kind == QuestionAnswer));
        Assert.Equal("1", await KeysAsync());

        Task<string> KeysAsync() => stage.AskAsync("select count(*) from admin.audit_records where what = 'bank-key-seen'");
    }

    /// <summary>
    /// "I don't know it" with the wrong time counts for nothing at all: it doesn't end the payment, and it doesn't show that the bank has it
    /// either. Once the bank's clock is right again, the same words count.
    /// </summary>
    [Fact]
    public async Task A_bank_whose_clock_is_wrong_cannot_say_that_it_never_had_a_payment()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = Messenger.Lost;
        stage.Messenger.OnEnvelopes = (_, claims) => MoveTime(claims, minutes: -60);

        Assert.Equal("checking", (await stage.WaitAsync(payment, 30 * Minute))[^1].State);
        Assert.Equal(["WrongTime"], (await KindsAsync(stage, payment)).Where(one => one.Kind == QuestionAnswer).Select(one => one.Report).Distinct());

        stage.Messenger.OnEnvelopes = null;
        Assert.Equal("refused", await stage.TurnAsync(payment, Minute));
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
    }

    /// <summary>
    /// It may be an old answer that somebody has recorded, so it doesn't even show that the bank has the payment. If its time is wrong too,
    /// that changes nothing.
    /// </summary>
    [Theory]
    [InlineData("another question", 0)]
    [InlineData("another question", -60)]
    [InlineData(null, 0)]
    public async Task An_answer_to_another_question_is_kept_and_shows_nothing(string? question, int minutesOff)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = Messenger.AnswerLost;
        stage.Messenger.OnEnvelopes = (_, claims) =>
        {
            MoveTime(claims, minutesOff);
            claims.Remove("in_reply_to");
            if (question is not null)
            {
                claims["in_reply_to"] = question;
            }
        };

        Assert.Equal("sending", await stage.TurnAsync(payment));

        Assert.Equal((QuestionAnswer, "AnotherQuestion"), Assert.Single(await KindsAsync(stage, payment), one => one.Report != ""));
        Assert.Equal("", await stage.ReadAsync(payment, "heard_at"));
        stage.Messenger.OnEnvelopes = null;
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
    }

    /// <summary>
    /// Nobody knows whose word it is. And under the name of a balance it could have one in it, which is never stored (docs/agents/money.md),
    /// also if the bank has signed it and its time is wrong too.
    /// </summary>
    [Theory]
    [InlineData("signed by somebody else", 0)]
    [InlineData("for somebody else", 0)]
    [InlineData("a balance", 0)]
    [InlineData("a balance", -60)]
    public async Task What_is_not_the_word_of_the_bank_or_not_about_a_payment_is_not_kept(string what, int minutesOff)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = Messenger.AnswerLost;
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        stage.Messenger.Forger = what == "signed by somebody else" ? stranger : null;
        stage.Messenger.OnEnvelopes = (header, claims) =>
        {
            MoveTime(claims, minutesOff);
            if (what == "for somebody else")
            {
                claims["aud"] = "another-partner";
            }
            else if (what == "a balance")
            {
                header["typ"] = "camt.052.001.08+jwt";
            }
        };

        Assert.Equal("sending", await stage.TurnAsync(payment));

        Assert.Equal([(Order, ""), (Question, "")], (await KindsAsync(stage, payment)).Order());
        Assert.Equal("", await stage.ReadAsync(payment, "heard_at"));
    }

    private static void MoveTime(Dictionary<string, object> claims, int minutes)
    {
        foreach (var name in (string[])["iat", "exp"])
        {
            claims[name] = ((JsonElement)claims[name]).GetInt64() + (60 * minutes);
        }
    }
}
