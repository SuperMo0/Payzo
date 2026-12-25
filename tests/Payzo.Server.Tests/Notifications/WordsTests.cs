using System.Buffers.Text;
using System.Security.Cryptography;
using Payzo.Server.Modules.Notifications.Wording;

namespace Payzo.Server.Tests.Notifications;

/// <summary>How amounts are written, and that the tests can read what a browser reads.</summary>
public sealed class WordsTests
{
    [Theory]
    [InlineData(1, "0.01 ليرة")]
    [InlineData(100, "1 ليرة")]
    [InlineData(200, "2 ليرة")]
    [InlineData(300, "3 ليرات")]
    [InlineData(1_000, "10 ليرات")]
    [InlineData(1_100, "11 ليرة")]
    [InlineData(10_000, "100 ليرة")]
    [InlineData(10_300, "103 ليرات")]
    [InlineData(350, "3.50 ليرة")]
    [InlineData(5_000_000, "50,000 ليرة")]
    [InlineData(123_456_789, "1,234,567.89 ليرة")]
    public void Amounts_are_written_as_in_the_app(long hundredths, string expected) =>
        Assert.Equal($"وصلتك {expected}", Plain(Words.In("ar", isTestMoney: false).Received(hundredths, "لمى").Title));

    /// <summary>"Your payment arrived" would be the same words in Arabic for one that somebody got.</summary>
    [Fact]
    public void A_receipt_says_whether_somebody_sent_or_got_the_money()
    {
        var (words, facts) = (Words.In("ar", isTestMoney: true), new ReceiptFacts(150_000, "Lama", "019b", new(2026, 12, 25, 9, 5, 0), null, new("https://payzo.example/activity/1")));

        Assert.Equal("أموال تجريبية: وصلت الدفعة التي أرسلتها: 1,500 ليرة", Plain(words.ReceiptForPaying(facts).Subject));
        Assert.Equal("أموال تجريبية: وصلتك 1,500 ليرة", Plain(words.ReceiptForGetting(facts).Subject));
    }

    /// <summary>With real money nothing says "test money", and with test money everything does, before anything else.</summary>
    [Theory]
    [InlineData("ar", "أموال تجريبية: ")]
    [InlineData("en", "Test money: ")]
    public void Test_money_is_called_that_in_every_message(string language, string expected)
    {
        var (test, real) = (Words.In(language, isTestMoney: true), Words.In(language, isTestMoney: false));
        foreach (var say in (Func<Words, NotificationText>[])[words => words.Received(100, "ل"), words => words.OnItsWay(100, "ل"), words => words.NeverCame(100, "ل"), words => words.CameBack(100, "ل")])
        {
            Assert.Equal(expected + say(real).Title, say(test).Title);
            Assert.DoesNotContain(expected.Trim(' ', ':'), say(real).Title + say(real).Body, StringComparison.Ordinal);
        }
    }

    /// <summary>The same for emails. The one with the code isn't about money, but whoever gets it should know that all of this is only tried out.</summary>
    [Theory]
    [InlineData("ar", "أموال تجريبية")]
    [InlineData("en", "test money")]
    public void Test_money_is_called_that_in_every_email(string language, string expected)
    {
        var facts = new ReceiptFacts(150_000, "Lama", "019b2f3a000070008000000000000001", new(2026, 12, 25, 9, 5, 0), new(2026, 12, 25, 9, 7, 0), new("https://payzo.example/activity/1"));
        foreach (var write in (Func<Words, EmailText>[])[words => words.ReceiptForGetting(facts), words => words.ReceiptForPaying(facts), words => words.ReceiptForComingBack(facts), words => words.ConfirmAddress("123456")])
        {
            var (test, real) = (write(Words.In(language, isTestMoney: true)), write(Words.In(language, isTestMoney: false)));
            Assert.Contains(expected, AllOf(test), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(expected, AllOf(real), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Lama", test.Subject, StringComparison.Ordinal);
            if (test.Code is null)
            {
                Assert.StartsWith(expected, test.Subject, StringComparison.OrdinalIgnoreCase);
            }
        }

        static string AllOf(EmailText text) => string.Join('\n', [text.Subject, text.Title, text.Note, .. text.Paragraphs, .. text.AfterCode, .. text.Footer]);
    }

    /// <summary>Months as people in Syria call them. The server's image knows no languages, so these are written by hand.</summary>
    [Theory]
    [InlineData("ar", 1, "2 كانون الثاني 2027، 00:05")]
    [InlineData("ar", 2, "2 شباط 2027، 00:05")]
    [InlineData("ar", 3, "2 آذار 2027، 00:05")]
    [InlineData("ar", 4, "2 نيسان 2027، 00:05")]
    [InlineData("ar", 5, "2 أيار 2027، 00:05")]
    [InlineData("ar", 6, "2 حزيران 2027، 00:05")]
    [InlineData("ar", 7, "2 تموز 2027، 00:05")]
    [InlineData("ar", 8, "2 آب 2027، 00:05")]
    [InlineData("ar", 9, "2 أيلول 2027، 00:05")]
    [InlineData("ar", 10, "2 تشرين الأول 2027، 00:05")]
    [InlineData("ar", 11, "2 تشرين الثاني 2027، 00:05")]
    [InlineData("ar", 12, "2 كانون الأول 2027، 00:05")]
    [InlineData("en", 9, "2 September 2027, 00:05")]
    public void Days_are_written_as_in_the_app(string language, int month, string expected) => Assert.Contains(
        Words.In(language, isTestMoney: true).ReceiptForGetting(new(100, "Lama", "019b", new(2027, month, 2, 0, 5, 0), null, new("https://payzo.example/activity/1"))).Facts,
        fact => fact.Value == expected);

    /// <summary>The example in RFC 8291, section 5. If the tests read notifications wrongly, they would prove nothing.</summary>
    [Fact]
    public void The_pretend_phone_reads_the_example_of_the_standard()
    {
        var point = Base64Url.DecodeFromChars("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4");
        using var phone = new PretendPhone(
            ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                D = Base64Url.DecodeFromChars("q1dXpw3UpT5VOmu_cf_v6ih07Aems3njxI-JWgLcM94"),
                Q = new() { X = point[1..33], Y = point[33..] },
            }),
            Base64Url.DecodeFromChars("BTBZMqHH6r4Tts7J_aSIgg"));

        Assert.Equal(
            "When I grow up, I want to be a watermelon",
            phone.Read(Base64Url.DecodeFromChars(
                "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN")));
    }

    private static string Plain(string text) => text.Replace("\u2066", "", StringComparison.Ordinal).Replace("\u2069", "", StringComparison.Ordinal);
}
