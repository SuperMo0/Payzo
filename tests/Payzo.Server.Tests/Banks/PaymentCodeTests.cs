using System.Globalization;
using BankMessages;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// What a bank's words about a payment mean, and which answers don't count. The messages here are written by hand, so that a
/// mistake in our own can't hide.
/// </summary>
public sealed class PaymentCodeTests
{
    private static readonly PaymentOrder Payment = new(
        Guid.Parse("019b45a1-7c1e-7d2a-9d57-0a1b2c3d4e5f"), Guid.Parse("8a562c67-ca16-48ba-b074-65581be6f001"),
        new("jasmine", "111111111111"), new("cloud", "222222222222"), 125_050, Fee: 0, ApprovedWith.Pin, DateTimeOffset.UnixEpoch, Signed: null);

    private const string Reference = "019b45a17c1e7d2a9d570a1b2c3d4e5f";
    private const string Uetr = "8a562c67-ca16-48ba-b074-65581be6f001";

    /// <summary>
    /// The table of ADR 0005. Only two codes are a refusal, and only if we know every reason and none is about a repeat. A bank
    /// can give several, in any order.
    /// </summary>
    [Theory]
    [InlineData("ACCC", null, "Arrived")]
    [InlineData("ACSC", null, "Settled")]
    [InlineData("RJCT", null, "Refused")]
    [InlineData("RJCT", "AM04", "Refused")]
    [InlineData("RJCT", "MS03", "Refused")]
    [InlineData("RJCT", "TM01", "Refused")]
    [InlineData("RJCT", "AM04 AM14", "Refused")]
    [InlineData("RJCT", "XXXX", "Unknown")]
    [InlineData("RJCT", "?", "Unknown")] // in the bank's own words
    [InlineData("RJCT", "AM04 ?", "Unknown")]
    [InlineData("RJCT", "AB03", "Unknown")] // it took too long somewhere, and by then the money may have moved
    [InlineData("RJCT", "RF01", "Unknown")]
    [InlineData("RJCT", "AM07", "Unknown")] // an authority has blocked the amount, so it may be stuck
    [InlineData("RJCT", "SL16", "Refused")]
    [InlineData("CANC", null, "Refused")]
    [InlineData("CANC", "CUST", "Refused")]
    [InlineData("CANC", "XXXX", "Unknown")]
    [InlineData("CANC", "DUPL", "NotDone")]
    [InlineData("RJCT", "MS03 AM05", "NotDone")]
    [InlineData("RJCT", "AM05 MS03", "NotDone")]
    [InlineData("RJCT", "? DU04", "NotDone")]
    [InlineData("RJCT", "AM05", "NotDone")]
    [InlineData("RJCT", "DUPL", "NotDone")]
    [InlineData("RJCT", "DU01", "NotDone")]
    [InlineData("RJCT", "DU02", "NotDone")]
    [InlineData("RJCT", "DU03", "NotDone")]
    [InlineData("RJCT", "DU04", "NotDone")]
    [InlineData("RJCT", "DU05", "NotDone")]
    [InlineData("BLCK", null, "Blocked")]
    [InlineData("RCVD", null, "NotDone")]
    [InlineData("PDNG", null, "NotDone")]
    [InlineData("ACSP", null, "NotDone")]
    [InlineData("ACWP", null, "NotDone")]
    [InlineData("ACTC", null, "NotDone")]
    [InlineData("rjct", null, "Unknown")]
    [InlineData("DONE", null, "Unknown")]
    [InlineData("", null, "Unknown")]
    public void A_code_means_what_the_table_says_and_an_unknown_one_nothing(string code, string? reasons, string says) =>
        Assert.Equal(says, PaymentCodes.Read(code, reasons?.Split(' ') ?? [], canKnowOfArrival: true).ToString());

    /// <summary>The payer's bank alone can't know what happened at the other one.</summary>
    [Fact]
    public void It_arrived_counts_only_from_somebody_who_can_know() =>
        Assert.Equal(BankSays.Settled, PaymentCodes.Read("ACCC", [], canKnowOfArrival: false));

    [Theory]
    [InlineData("AM04", "NotEnoughMoney")]
    [InlineData("AM14", "OverBankLimit")]
    [InlineData("SL15", "OverBankLimit")] // so many payments in a period
    [InlineData("SL16", "OverBankLimit")] // so much money in a period
    [InlineData("AC04", "AccountNotUsable")]
    [InlineData("TM01", "Other")]
    [InlineData("MS03 AM04", "NotEnoughMoney")]
    [InlineData(null, "Other")]
    public void The_person_hears_why_if_they_can_do_something(string? reasons, string why) => Assert.Equal(why, PaymentCodes.WhyOf(reasons?.Split(' ') ?? []).ToString());

    /// <summary>ISO has another list for money that comes back, and two codes there mean something else than in a refusal.</summary>
    [Theory]
    [InlineData("AC04", "AccountNotUsable")]
    [InlineData("AC16", "AccountNotUsable")] // in a refusal: the number of a card is wrong
    [InlineData("AC14", "Other")] // here a bank on the way is wrong, and in a refusal the kind of account
    [InlineData("AM04", "Other")] // whatever it means, the payer had enough
    [InlineData("FOCR", "Other")]
    [InlineData(null, "Other")]
    public void Why_money_came_back_is_read_from_its_line(string? reason, string why)
    {
        var said = reason is null ? "" : $"<RtrInf><Rsn><Cd>{reason}</Cd></Rsn></RtrInf>";
        var lines = Lines(Line("A-1", "DBIT"), Line("A-2", "CRDT").Replace("</Refs>", $"</Refs>{said}", StringComparison.Ordinal));

        Assert.Equal([("A-1", "Other"), ("A-2", why)], PaymentMessages.ReadLines(lines, Payment, Payment.From).Select(line => (line.Reference, $"{line.WhyBack}")));
    }

    [Fact]
    public void An_answer_about_exactly_this_payment_is_read()
    {
        Assert.Equal("RJCT AM04", StatusIn(Status("RJCT", reason: "AM04")));
        Assert.Equal("ACCC", StatusIn(Status("ACCC")));
        Assert.Equal("ACCC", StatusIn(Status("ACCC", amount: "1250.5"))); // the same amount

        var lines = Lines(Line("A-1", "DBIT"), Line("A-2", "CRDT", amount: "250.50"), Line("A-3", "CRDT", status: "PDNG"));
        Assert.Equal([new("A-1", -125_050), new("A-2", 25_050)], PaymentMessages.ReadLines(lines, Payment, Payment.From)); // what is only announced isn't booked
        Assert.Empty(PaymentMessages.ReadLines(lines, Payment, Payment.To)); // they are in the other account
        Assert.Empty(PaymentMessages.ReadLines(Lines(), Payment, Payment.From));
    }

    /// <summary>ISO lets a bank give several reasons, in its own words too, and also for the message as a whole.</summary>
    [Fact]
    public void Every_reason_in_an_answer_is_read_wherever_it_stands()
    {
        const string first = "<StsRsnInf><Rsn><Cd>MS03</Cd></Rsn></StsRsnInf>";
        var one = Status("RJCT", reason: "MS03");

        Assert.Equal("RJCT MS03 AM05", StatusIn(one.Replace(first, first + "<StsRsnInf><Rsn><Cd>AM05</Cd></Rsn></StsRsnInf>", StringComparison.Ordinal)));
        Assert.Equal("RJCT ?", StatusIn(one.Replace("<Cd>MS03</Cd>", "<Prtry>Already sent, 111111111111</Prtry>", StringComparison.Ordinal)));
        Assert.Equal("RJCT MS03 ?", StatusIn(one.Replace(first, first + "<StsRsnInf><AddtlInf>Already sent</AddtlInf></StsRsnInf>", StringComparison.Ordinal)));
        Assert.Equal("RJCT AM05 MS03", StatusIn(one.Replace("</OrgnlMsgNmId>", "</OrgnlMsgNmId><StsRsnInf><Rsn><Cd>AM05</Cd></Rsn></StsRsnInf>", StringComparison.Ordinal)));
        Assert.Equal("RJCT DU02 MS03", StatusIn(one.Replace("</OrgnlPmtInfId>", "</OrgnlPmtInfId><StsRsnInf><Rsn><Cd>DU02</Cd></Rsn></StsRsnInf>", StringComparison.Ordinal)));
    }

    private static string StatusIn(string message)
    {
        var (code, reasons) = PaymentMessages.ReadStatus(message, Payment);
        return string.Join(' ', [code, .. reasons]);
    }

    [Theory]
    [InlineData("reference", "019b45a17c1e7d2a9d570a1b2c3d4e50")]
    [InlineData("uetr", "8a562c67-ca16-48ba-b074-65581be6f002")]
    [InlineData("from", "333333333333")]
    [InlineData("fromBank", "cloud")]
    [InlineData("to", "333333333333")]
    [InlineData("toBank", "jasmine")]
    [InlineData("amount", "1250.51")]
    [InlineData("amount", "125050")] // the old lira, or hundredths taken for lira
    public void An_answer_that_is_about_something_else_is_noticed(string what, string value)
    {
        string Or(string name, string right) => what == name ? value : right;

        Assert.Throws<AnswerDoesNotFitException>(() => PaymentMessages.ReadStatus(
            Status("ACCC", null, Or("reference", Reference), Or("uetr", Uetr), Or("from", "111111111111"), Or("fromBank", "jasmine"), Or("to", "222222222222"), Or("toBank", "cloud"), Or("amount", "1250.50")),
            Payment));
    }

    [Fact]
    public void An_answer_in_another_currency_or_about_two_payments_makes_no_sense()
    {
        Assert.Throws<BadMessageException>(() => PaymentMessages.ReadStatus(Status("ACCC").Replace("SYP", "USD", StringComparison.Ordinal), Payment));
        var once = Status("ACCC");
        var transfer = once[once.IndexOf("<TxInfAndSts>", StringComparison.Ordinal)..(once.IndexOf("</TxInfAndSts>", StringComparison.Ordinal) + "</TxInfAndSts>".Length)];
        Assert.Throws<BadMessageException>(() => PaymentMessages.ReadStatus(once.Replace(transfer, transfer + transfer, StringComparison.Ordinal), Payment));
        Assert.Throws<BadMessageException>(() => PaymentMessages.ReadStatus(once.Replace("<TxSts>ACCC</TxSts>", "", StringComparison.Ordinal), Payment));
    }

    /// <summary>What is missing in an answer isn't right just because it isn't wrong.</summary>
    [Theory]
    [InlineData("OrgnlTxRef")]
    [InlineData("OrgnlUETR")]
    [InlineData("OrgnlEndToEndId")]
    [InlineData("DbtrAcct")]
    [InlineData("DbtrAgt")]
    [InlineData("CdtrAcct")]
    [InlineData("CdtrAgt")]
    [InlineData("Amt")]
    public void An_answer_that_leaves_something_out_does_not_fit(string element)
    {
        var whole = Status("ACCC");
        var (start, end) = (whole.IndexOf($"<{element}>", StringComparison.Ordinal), whole.IndexOf($"</{element}>", StringComparison.Ordinal) + element.Length + 3);

        Assert.Throws<AnswerDoesNotFitException>(() => PaymentMessages.ReadStatus(whole.Remove(start, end - start), Payment));
    }

    [Fact]
    public void A_line_of_another_payment_or_account_does_not_fit()
    {
        foreach (var other in (string[])[
            Lines(Line("A-1", "DBIT", reference: "019b45a17c1e7d2a9d570a1b2c3d4e50")),
            Lines(Line("A-1", "DBIT", uetr: "8a562c67-ca16-48ba-b074-65581be6f002")),
            Lines(Line("A-1", "DBIT")).Replace("111111111111", "333333333333", StringComparison.Ordinal)])
        {
            Assert.Throws<AnswerDoesNotFitException>(() => PaymentMessages.ReadLines(other, Payment, Payment.From));
        }

        Assert.Throws<BadMessageException>(() => PaymentMessages.ReadLines(Lines(Line(null, "DBIT")), Payment, Payment.From));
        Assert.Throws<BadMessageException>(() => PaymentMessages.ReadLines(Lines(Line("A-1", "DBIT")).Replace("SYP", "USD", StringComparison.Ordinal), Payment, Payment.From));
        Assert.Throws<BadMessageException>(() => PaymentMessages.ReadLines(Lines(Line("A-1", "DBIT", amount: "1250.505")), Payment, Payment.From));
    }

    [Fact]
    public void What_Payzo_orders_has_everything_a_bank_needs_and_nothing_about_the_person()
    {
        var order = PaymentMessages.WriteOrder("a-message", Payment, new DateTimeOffset(2026, 12, 22, 17, 0, 0, TimeSpan.Zero));

        foreach (var part in (string[])[
            $"<EndToEndId>{Reference}</EndToEndId>", $"<UETR>{Uetr}</UETR>", """<InstdAmt Ccy="SYP">1250.50</InstdAmt>""", "<MsgId>a-message</MsgId>",
            "<Id>111111111111</Id>", "<Id>222222222222</Id>", "<Id>jasmine</Id>", "<Id>cloud</Id>", "<Prtry>PIN checked at 1970-01-01T00:00:00Z</Prtry>"])
        {
            Assert.Contains(part, order, StringComparison.Ordinal);
        }

        Assert.Contains("<Dbtr />", order, StringComparison.Ordinal);
        Assert.DoesNotContain("<Cdtr>", order, StringComparison.Ordinal);
        Assert.DoesNotContain("<Ustrd>", order, StringComparison.Ordinal); // a note is for the two people
    }

    /// <summary>The bank keeps this as proof. So it never says "PIN" about something else, or that a passkey was checked without what the phone signed.</summary>
    [Fact]
    public void A_bank_is_told_only_what_is_true_about_the_approval()
    {
        var withPasskey = Payment with { ApprovedWith = ApprovedWith.Passkey, Signed = new("id", "key", "asked", "phone", "signature", "salt", "until") };

        Assert.Contains("<Prtry>Passkey checked at 1970-01-01T00:00:00Z</Prtry>", PaymentMessages.WriteOrder("a", withPasskey, DateTimeOffset.UnixEpoch), StringComparison.Ordinal);
        Assert.Equal(new("id", "key", "asked", "phone", "signature", "salt", "until", "0.00"), PaymentMessages.ProofOf(withPasskey));
        Assert.Null(PaymentMessages.ProofOf(Payment));
        Assert.Throws<InvalidOperationException>(() => PaymentMessages.WriteOrder("a", withPasskey with { Signed = null }, DateTimeOffset.UnixEpoch));
    }

    /// <summary>A computer whose own language writes 1250,50 must not write that to a bank.</summary>
    [Fact]
    public void Amounts_are_written_the_same_way_on_every_computer()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            Assert.Contains(">1250.50<", PaymentMessages.WriteOrder("a", Payment, DateTimeOffset.UnixEpoch), StringComparison.Ordinal);
            Assert.Contains(">0.01<", PaymentMessages.WriteOrder("a", Payment with { Amount = 1 }, DateTimeOffset.UnixEpoch), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private static string Status(
        string code, string? reason = null, string reference = Reference, string uetr = Uetr, string from = "111111111111", string fromBank = "jasmine",
        string to = "222222222222", string toBank = "cloud", string amount = "1250.50") =>
        $"""
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:pain.002.001.10"><CstmrPmtStsRpt><GrpHdr><MsgId>a</MsgId><CreDtTm>2026-12-22T17:00:00Z</CreDtTm></GrpHdr><OrgnlGrpInfAndSts><OrgnlMsgId>b</OrgnlMsgId><OrgnlMsgNmId>pain.001.001.09</OrgnlMsgNmId></OrgnlGrpInfAndSts><OrgnlPmtInfAndSts><OrgnlPmtInfId>c</OrgnlPmtInfId><TxInfAndSts><OrgnlEndToEndId>{reference}</OrgnlEndToEndId><OrgnlUETR>{uetr}</OrgnlUETR><TxSts>{code}</TxSts>{(reason is null ? "" : $"<StsRsnInf><Rsn><Cd>{reason}</Cd></Rsn></StsRsnInf>")}<OrgnlTxRef><Amt><InstdAmt Ccy="SYP">{amount}</InstdAmt></Amt><DbtrAcct><Id><Othr><Id>{from}</Id></Othr></Id></DbtrAcct><DbtrAgt><FinInstnId><Othr><Id>{fromBank}</Id></Othr></FinInstnId></DbtrAgt><CdtrAgt><FinInstnId><Othr><Id>{toBank}</Id></Othr></FinInstnId></CdtrAgt><CdtrAcct><Id><Othr><Id>{to}</Id></Othr></Id></CdtrAcct></OrgnlTxRef></TxInfAndSts></OrgnlPmtInfAndSts></CstmrPmtStsRpt></Document>
        """;

    /// <summary>A report about the payer's account.</summary>
    private static string Lines(params string[] lines) =>
        $"""
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.052.001.08"><BkToCstmrAcctRpt><GrpHdr><MsgId>a</MsgId><CreDtTm>2026-12-22T17:00:00Z</CreDtTm></GrpHdr><Rpt><Id>b</Id><Acct><Id><Othr><Id>111111111111</Id></Othr></Id></Acct>{string.Concat(lines)}</Rpt></BkToCstmrAcctRpt></Document>
        """;

    private static string Line(string? bankReference, string direction, string amount = "1250.50", string status = "BOOK", string reference = Reference, string uetr = Uetr) =>
        $"""<Ntry><Amt Ccy="SYP">{amount}</Amt><CdtDbtInd>{direction}</CdtDbtInd><Sts><Cd>{status}</Cd></Sts>{(bankReference is null ? "" : $"<AcctSvcrRef>{bankReference}</AcctSvcrRef>")}<BkTxCd><Prtry><Cd>x</Cd></Prtry></BkTxCd><NtryDtls><TxDtls><Refs><EndToEndId>{reference}</EndToEndId><UETR>{uetr}</UETR></Refs></TxDtls></NtryDtls></Ntry>""";
}
