using System.Globalization;
using System.Xml.Linq;
using BankMessages;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Connections.Gateway;

namespace Payzo.Server.Tests.Banks;

/// <summary>How a bank's words about a balance become an amount of Payzo, and which words are refused.</summary>
public sealed class BalanceMessageTests
{
    private const string Id = "0f8fad5bd9cb469fa16570867728950e";
    private const string Account = "429511280739";

    [Theory]
    [InlineData("0", 0)]
    [InlineData("0.01", 1)]
    [InlineData("0.1", 10)]
    [InlineData("1", 100)]
    [InlineData("1250.50", 125_050)]
    [InlineData("1250.50000", 125_050)]
    [InlineData("8.29", 829)] // 828.9999… for whoever counts with floating point
    [InlineData("250000.00", 25_000_000)]
    [InlineData("9999999999999999.99", 999_999_999_999_999_999)] // the most that ISO's 18 digits can say
    public void Decimals_of_a_bank_become_whole_hundredths(string amount, long hundredths)
    {
        Assert.Equal(hundredths, Read(Answer(amount: amount)));
        Assert.Equal(-hundredths, Read(Answer(amount: amount, direction: "DBIT")));
    }

    [Theory]
    [InlineData("0.001")]
    [InlineData("1250.505")]
    [InlineData("92233720368547758.08")]
    [InlineData("999999999999999999")]
    [InlineData("-5")]
    [InlineData("1,250.50")]
    [InlineData("1e3")]
    [InlineData("")]
    public void An_amount_that_is_no_whole_number_of_hundredths_is_never_rounded(string amount) =>
        Assert.Throws<BadMessageException>(() => Read(Answer(amount: amount)));

    [Theory]
    [InlineData("USD")]
    [InlineData("syp")]
    [InlineData("")]
    public void Another_currency_is_refused(string currency) =>
        Assert.Throws<BadMessageException>(() => Read(Answer(currency: currency)));

    [Fact]
    public void Lira_refuses_by_itself_what_a_schema_would_let_through()
    {
        Assert.Equal(-1, Lira.ToHundredths(-0.01m, "SYP"));
        Assert.Equal(long.MaxValue, Lira.ToHundredths(92_233_720_368_547_758.07m, "SYP"));
        Assert.Throws<BadMessageException>(() => Lira.ToHundredths(92_233_720_368_547_758.08m, "SYP"));
        Assert.Throws<BadMessageException>(() => Lira.ToHundredths(decimal.MaxValue / 100, "SYP"));
        Assert.Throws<BadMessageException>(() => Lira.ToHundredths(0.005m, "SYP"));
        Assert.Throws<BadMessageException>(() => Lira.ToHundredths(1, "EUR"));
    }

    [Fact]
    public void An_answer_about_something_else_is_refused()
    {
        Assert.Throws<BadMessageException>(() => Read(Answer(id: "another-question")));
        Assert.Throws<BadMessageException>(() => Read(Answer(account: "429511280730")));
        Assert.Throws<BadMessageException>(() => Read(Answer(kind: "OPBD"))); // what was there this morning
        Assert.Throws<BadMessageException>(() => Read(Answer().Replace("<Cd>ITAV</Cd>", "<Prtry>ITAV</Prtry>", StringComparison.Ordinal)));
        Assert.Throws<BadMessageException>(() => Read(Twice(Answer(), "Bal"))); // which of the two is it?
        Assert.Throws<BadMessageException>(() => Read(Twice(Answer(), "Rpt")));
    }

    [Fact]
    public void The_right_balance_is_found_among_others()
    {
        var morning = Answer(kind: "OPBD", amount: "7");
        var now = Answer(amount: "1250.50");
        var both = now.Replace("<Bal>", $"{morning[morning.IndexOf("<Bal>", StringComparison.Ordinal)..(morning.IndexOf("</Bal>", StringComparison.Ordinal) + 6)]}<Bal>", StringComparison.Ordinal);

        Assert.Equal(125_050, Read(both));
    }

    [Fact]
    public void An_account_can_also_be_named_by_its_IBAN()
    {
        const string iban = "DE89370400440532013000"; // the example in every guide to IBANs
        var answer = Answer().Replace($"<Othr><Id>{Account}</Id></Othr>", $"<IBAN>{iban}</IBAN>", StringComparison.Ordinal);

        Assert.Equal(25_000_000, BalanceMessages.Read(answer, Id, iban));
        Assert.Throws<BadMessageException>(() => Read(answer));
    }

    /// <summary>A reader that follows these opens files on our server, calls addresses inside of our network, or fills the memory.</summary>
    [Theory]
    [InlineData("""<!DOCTYPE Document [<!ENTITY x SYSTEM "file:///etc/passwd">]>""")]
    [InlineData("""<!DOCTYPE Document [<!ENTITY x SYSTEM "http://169.254.169.254/">]>""")]
    [InlineData("""<!DOCTYPE Document SYSTEM "http://169.254.169.254/x.dtd">""")]
    [InlineData("""<!DOCTYPE Document [<!ENTITY a "ha"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;"><!ENTITY x "&b;&b;&b;&b;&b;&b;&b;&b;">]>""")]
    public void A_message_with_a_DTD_is_refused(string declaration)
    {
        Assert.Throws<BadMessageException>(() => Read(declaration + Answer().Replace("<Id>report</Id>", "<Id>&x;</Id>", StringComparison.Ordinal)));
        Assert.Throws<BadMessageException>(() => Read(declaration + Answer()));
    }

    [Fact]
    public void A_message_that_does_not_fit_the_schema_is_refused()
    {
        foreach (var bad in (string[])[
            "",
            "nonsense",
            "<Document/>",
            Answer().Replace("camt.052.001.08", "camt.052.001.02", StringComparison.Ordinal), // another version
            Answer().Replace("camt.052.001.08", "camt.053.001.08", StringComparison.Ordinal), // another message
            Answer().Replace(" xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.052.001.08\"", "", StringComparison.Ordinal),
            Answer().Replace("<Id>report</Id>", "", StringComparison.Ordinal),
            Answer().Replace("<Id>report</Id>", "<Id>report</Id><Surprise/>", StringComparison.Ordinal),
            Answer().Replace("CRDT", "MAYBE", StringComparison.Ordinal),
            Answer() + Answer()])
        {
            Assert.Throws<BadMessageException>(() => Read(bad));
        }
    }

    [Fact]
    public void The_question_names_the_account_and_what_it_wants_to_know()
    {
        var asked = XElement.Parse(BalanceMessages.Ask(Id, Account, DateTimeOffset.Parse("2026-12-22T12:00:00+03:00", CultureInfo.InvariantCulture)));

        Assert.Equal("{urn:iso:std:iso:20022:tech:xsd:camt.060.001.05}Document", asked.Name.ToString());
        Assert.Equal((Id, "2026-12-22T09:00:00Z"), (ValueOf("MsgId"), ValueOf("CreDtTm")));
        Assert.Equal((Account, "SYP", "camt.052.001.08", "ITAV"), (ValueOf("Othr"), ValueOf("Ccy"), ValueOf("ReqdMsgNmId"), ValueOf("ReqdBalTp")));

        string ValueOf(string name) => asked.Descendants().Single(one => one.Name.LocalName == name).Value;
    }

    private static long Read(string answer) => BalanceMessages.Read(answer, Id, Account);

    private static string Twice(string answer, string element)
    {
        var (from, to) = (answer.IndexOf($"<{element}>", StringComparison.Ordinal), answer.IndexOf($"</{element}>", StringComparison.Ordinal) + element.Length + 3);
        return answer[..to] + answer[from..to] + answer[to..];
    }

    /// <summary>Written by hand from ISO's schema, and not by the gateway.</summary>
    private static string Answer(
        string id = Id, string account = Account, string kind = "ITAV", string amount = "250000.00", string currency = "SYP", string direction = "CRDT") =>
        $"""
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.052.001.08"><BkToCstmrAcctRpt>
          <GrpHdr><MsgId>answer</MsgId><CreDtTm>2026-12-22T09:00:01Z</CreDtTm><OrgnlBizQry><MsgId>{id}</MsgId></OrgnlBizQry></GrpHdr>
          <Rpt>
            <Id>report</Id>
            <Acct><Id><Othr><Id>{account}</Id></Othr></Id></Acct>
            <Bal><Tp><CdOrPrtry><Cd>{kind}</Cd></CdOrPrtry></Tp><Amt Ccy="{currency}">{amount}</Amt><CdtDbtInd>{direction}</CdtDbtInd><Dt><Dt>2026-12-22</Dt></Dt></Bal>
          </Rpt>
        </BkToCstmrAcctRpt></Document>
        """;
}
