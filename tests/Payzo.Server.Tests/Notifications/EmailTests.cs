using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Notifications;

/// <summary>One Payzo with a worker for all tests of <see cref="EmailTests"/>.</summary>
public sealed class EmailStage(PayzoServer server) : IAsyncLifetime
{
    internal WorkerStage Stage { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Stage = await WorkerStage.StartAsync(server, "payzo_emails");

    public ValueTask DisposeAsync() => Stage.DisposeAsync();
}

/// <summary>Who gets a receipt by email, what stands in it, and what it takes to add an address.</summary>
public sealed class EmailTests(PayzoServer server, EmailStage shared) : IClassFixture<EmailStage>
{
    private const string Wrong = "000000";

    private readonly WorkerStage _stage = shared.Stage;

    [Fact]
    public async Task Whoever_confirms_an_address_gets_a_receipt_there_for_money_that_arrives()
    {
        var (payer, recipient) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        var address = WorkerStage.NewAddress();
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), await KindsAsync(recipient.Browser));

        Assert.Equal(HttpStatusCode.NoContent, (await WorkerStage.AddEmailAsync(recipient.Browser, address)).Status);
        var code = Assert.Single(await _stage.MailAsync(address));
        await WorkerStage.UntilCodeIsAsync(recipient.Browser, "sent");
        var waiting = await WorkerStage.EmailsOfAsync(recipient.Browser);
        Assert.Equal((JsonValueKind.Null, address), (waiting.Email.ValueKind, waiting.New.GetProperty("address").GetString()));
        Assert.Equal((HttpStatusCode.NoContent, null), Of(await WorkerStage.TypeCodeAsync(recipient.Browser, code.Code)));

        var (email, added) = await WorkerStage.EmailsOfAsync(recipient.Browser);
        Assert.Equal((address, true, true), (email.GetProperty("address").GetString(), email.GetProperty("getsReceipts").GetBoolean(), email.GetProperty("takesMail").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, added.ValueKind);

        var payment = await _stage.PayAsync(payer, recipient, 125_050, "اتصل بالرقم 0999");
        var receipt = (await _stage.MailAsync(address, 2))[1];

        Assert.Equal("أموال تجريبية: وصلتك \u20661,250.50\u2069 ليرة", receipt.Subject);
        Assert.Contains("أموال تجريبية", receipt.Html, StringComparison.Ordinal); // and not a number for each letter, which would take six times as long
        foreach (var part in (string[])[receipt.Text, receipt.Page.Body!.TextContent])
        {
            Assert.Contains("أموال تجريبية", part, StringComparison.Ordinal);
            Assert.Contains("1,250.50", part, StringComparison.Ordinal);
            Assert.Contains(payer.Name, part, StringComparison.Ordinal);
            Assert.Contains(InGroups(payment), part, StringComparison.Ordinal);
            Assert.Contains(await InSyriaAsync(payment), part, StringComparison.Ordinal);
        }

        Assert.Contains($"https://payzo.example/activity/{payment}", receipt.Text, StringComparison.Ordinal);
        Assert.Contains($"https://payzo.example/activity/{payment}", receipt.Page.Links.Select(link => link.GetAttribute("href")));

        // The note is somebody else's text. And whoever reads the mailbox too, or breaks into it, learns nothing about an account.
        foreach (var secret in (string[])["0999", payer.AccountNumber[^4..], recipient.AccountNumber[^4..], payer.Phone[4..], recipient.Phone[4..], "الياسمين", "250,000"])
        {
            Assert.DoesNotContain(secret, receipt.Text + receipt.Html, StringComparison.Ordinal);
        }
    }

    /// <summary>The bank of a typed account told no name. While this release still runs, the end of the number stands in its place, on the phone and in the email.</summary>
    [Fact]
    public async Task Where_a_bank_told_no_name_people_are_told_the_end_of_the_number()
    {
        var (payer, account) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync("cloud"));
        var (phone, address) = (await _stage.SwitchOnAsync(payer), await _stage.GetReceiptsAsync(payer.Browser));
        var payment = await payer.PayAsync(account, 75_000);
        await _stage.TypeAccountAsync(payment, isNamed: false);

        await _stage.StepAsync(payment, PaymentState.Completed);
        var receipt = (await _stage.MailAsync(address, 2))[1];
        await _stage.GoesBackAsync(payment, 30_000);
        var back = Assert.Single(await WorkerStage.GotAsync(phone));

        var end = $"•••• {account.AccountNumber[^4..]}";
        Assert.Contains(end, receipt.Text, StringComparison.Ordinal);
        Assert.Equal($"كنت قد أرسلت \u2066750\u2069 ليرة إلى \u2068{end}\u2069. هذا جزء منها، وهو في حسابك من جديد.", back.Body);
    }

    [Fact]
    public async Task Whoever_paid_gets_a_receipt_too_and_an_email_when_the_money_comes_back()
    {
        var (payer, recipient) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        payer.Browser.Headers["Accept-Language"] = "en";
        var (address, other) = (await _stage.GetReceiptsAsync(payer.Browser), await _stage.GetReceiptsAsync(recipient.Browser));

        var payment = await _stage.PayAsync(payer, recipient, 150_000, steps: PaymentState.Settled);
        await _stage.IsHandledAsync(payment, PaymentState.Settled);
        Assert.Equal((1, 1), (_stage.Mail.To(address).Length, _stage.Mail.To(other).Length)); // so far only the codes: a receipt says what is done
        await _stage.StepAsync(payment, PaymentState.Completed);
        var receipt = (await _stage.MailAsync(address, 2))[1];
        Assert.Equal("Test money: Your payment of \u20661,500\u2069 lira arrived", receipt.Subject);
        Assert.Contains(recipient.Name, receipt.Text, StringComparison.Ordinal);
        Assert.Contains(await InSyriaAsync(payment, english: true), receipt.Text, StringComparison.Ordinal);
        Assert.Equal(("en", "ltr"), (receipt.Page.DocumentElement.GetAttribute("lang"), receipt.Page.DocumentElement.GetAttribute("dir")));

        var lost = await _stage.PayAsync(payer, recipient, 70_000, steps: [PaymentState.Settled, PaymentState.Returned]);
        var back = (await _stage.MailAsync(address, 3))[2];
        await _stage.IsHandledAsync(lost, PaymentState.Returned);
        Assert.Equal("Test money: \u2066700\u2069 lira came back to you", back.Subject);
        Assert.Contains(recipient.Name, back.Text, StringComparison.Ordinal);
        Assert.Contains(InGroups(lost), back.Text, StringComparison.Ordinal);
        Assert.Contains("Why: The bank didn’t give a clear reason", back.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("other bank", back.Text, StringComparison.OrdinalIgnoreCase); // only their own has spoken
        Assert.DoesNotContain("keep this email", back.Text, StringComparison.Ordinal); // it was never completed, so there is no receipt

        var closed = await _stage.PayAsync(payer, recipient, 80_000, steps: PaymentState.Settled);
        await _stage.StepAsync(closed, PaymentState.Returned, PaymentReason.AccountNotUsable);
        var why = (await _stage.MailAsync(address, 4))[3];
        await _stage.IsHandledAsync(closed, PaymentState.Returned);
        Assert.Contains("Why: One of the two accounts can’t be used for payments now", why.Text, StringComparison.Ordinal);
        Assert.Equal(2, _stage.Mail.To(other).Length); // the code, and the receipt for what arrived
    }

    /// <summary>
    /// Whoever has a receipt has one that isn't the whole truth any more. So both get an email of its own for each part: how much, when, of which payment, and
    /// for the payer why. Whoever got the money and has no receipt for it gets none.
    /// </summary>
    [Fact]
    public async Task Whoever_has_a_receipt_gets_an_email_when_a_part_of_the_money_goes_back()
    {
        var (payer, recipient, late) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        var (address, other) = (await _stage.GetReceiptsAsync(payer.Browser), await _stage.GetReceiptsAsync(recipient.Browser));
        var payment = await _stage.PayAsync(payer, recipient, 75_000);
        await _stage.MailAsync(address, 2);
        await _stage.MailAsync(other, 2);

        await _stage.GoesBackAsync(payment, 30_000, sides: PaymentSide.Payer);
        var back = (await _stage.MailAsync(address, 3))[2];
        await _stage.IsBackHandledAsync(payment);
        Assert.Equal(2, _stage.Mail.To(other).Length); // their own bank hasn't said so yet
        await _stage.GoesBackAsync(payment, 30_000, sides: PaymentSide.Recipient);
        var away = (await _stage.MailAsync(other, 3))[2];

        Assert.Equal(("أموال تجريبية: عادت إليك \u2066300\u2069 ليرة", "أموال تجريبية: عادت \u2066300\u2069 ليرة من حسابك إلى المرسل"), (back.Subject, away.Subject));
        foreach (var (email, name) in ((ReceivedEmail, string)[])[(back, recipient.Name), (away, payer.Name)])
        {
            foreach (var part in (string[])[email.Text, email.Page.Body!.TextContent])
            {
                foreach (var said in (string[])["أموال تجريبية", "\u2066300\u2069 ليرة", "\u2066750\u2069 ليرة", name, InGroups(payment), await InSyriaAsync(payment), "إن وصلك إيصال بهذه الدفعة"])
                {
                    Assert.Contains(said, part, StringComparison.Ordinal);
                }
            }

            Assert.Contains($"https://payzo.example/activity/{payment}", email.Text, StringComparison.Ordinal);
        }

        const string why = "أحد الحسابين لا يقبل الدفعات الآن";
        Assert.Contains(why, back.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(why, away.Text, StringComparison.Ordinal); // it could say something about the payer
        Assert.DoesNotContain("السبب", away.Text, StringComparison.Ordinal);

        // Another part, in English, and of which the bank says nothing that helps.
        payer.Browser.Headers["Accept-Language"] = "en";
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.SendAsync(HttpMethod.Put, "/notifications/language", new { language = "en" })).Status);
        await _stage.GoesBackAsync(payment, 45_000, WhyRefused.Other);
        var rest = (await _stage.MailAsync(address, 4))[3];
        Assert.Equal("Test money: \u2066450\u2069 lira came back to you", rest.Subject);
        Assert.Contains("The bank didn’t give a clear reason", rest.Text, StringComparison.Ordinal);
        await _stage.MailAsync(other, 4);

        // The address came after the money had arrived. The payer hears of money that comes back also without a receipt, as always.
        var second = await _stage.PayAsync(payer, late, 100);
        await _stage.IsHandledAsync(second);
        var third = await _stage.GetReceiptsAsync(late.Browser);
        await _stage.GoesBackAsync(second, 100);
        await _stage.IsBackHandledAsync(second, 2);
        Assert.Equal((6, 1), (_stage.Mail.To(address).Length, _stage.Mail.To(third).Length));
    }

    /// <summary>
    /// After sixty days Payzo has forgotten whom it has told what (<see cref="TroubleTests"/>), and with that who has a receipt. So the recipient gets no email, and
    /// hears of it on the phone all the same.
    /// </summary>
    [Fact]
    public async Task Once_nobody_knows_who_has_a_receipt_only_the_payer_gets_an_email()
    {
        var (payer, recipient, phone) = await _stage.NewPairAsync();
        var (address, other) = (await _stage.GetReceiptsAsync(payer.Browser), await _stage.GetReceiptsAsync(recipient.Browser));
        var payment = await _stage.PayAsync(payer, recipient, 75_000);
        await _stage.IsHandledAsync(payment);
        await _stage.AskAsync($"delete from notifications.notices where about_id = '{payment}'");

        await _stage.GoesBackAsync(payment, 30_000);
        await _stage.IsBackHandledAsync(payment, 2);

        Assert.Equal((3, 2, 2), (_stage.Mail.To(address).Length, _stage.Mail.To(other).Length, phone.Got.Length));
    }

    /// <summary>What programs that read emails look at, and what keeps others from answering us (RFC 5322, 2045, 3834).</summary>
    [Fact]
    public async Task An_email_follows_the_standards_and_brings_nothing_along()
    {
        var (payer, recipient) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        var address = await _stage.GetReceiptsAsync(recipient.Browser);
        await _stage.PayAsync(payer, recipient, 100);

        foreach (var email in await _stage.MailAsync(address, 2))
        {
            Assert.Equal((address, "auto-generated", "ar"), (email.Header("To"), email.Header("Auto-Submitted"), email.Header("Content-Language")));
            Assert.EndsWith("<receipts@payzo.example>", email.Header("From"), StringComparison.Ordinal);
            Assert.EndsWith("@payzo.example>", email.Header("Message-Id"), StringComparison.Ordinal);
            Assert.StartsWith("multipart/alternative", email.Header("Content-Type"), StringComparison.Ordinal);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(_stage.Clock.GetUtcNow().ToUnixTimeSeconds()), DateTimeOffset.Parse(email.Header("Date")!, System.Globalization.CultureInfo.InvariantCulture));

            var page = email.Page;
            Assert.Equal(("ar", "rtl"), (page.DocumentElement.GetAttribute("lang"), page.DocumentElement.GetAttribute("dir")));
            Assert.Empty(page.QuerySelectorAll("script, img, link, iframe, object, form, video, svg, base"));
            Assert.DoesNotContain(page.All.SelectMany(element => element.Attributes), attribute => attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("url(", email.Html, StringComparison.OrdinalIgnoreCase);
            Assert.All(page.Links, link => Assert.StartsWith("https://payzo.example/", link.GetAttribute("href"), StringComparison.Ordinal));
        }
    }

    /// <summary>Names come from banks, and nobody promises that they are only letters.</summary>
    [Fact]
    public async Task A_name_is_only_text_whatever_stands_in_it()
    {
        const string name = "<img src=x onerror=alert(1)> & \"Lama\" </td><a href=https://evil.example>";
        var payer = await _stage.NewPersonAsync(called: name);
        var recipient = await _stage.NewPersonAsync();
        Assert.Equal(name, payer.Name);
        var address = await _stage.GetReceiptsAsync(recipient.Browser);

        await _stage.PayAsync(payer, recipient, 100);
        var receipt = (await _stage.MailAsync(address, 2))[1];

        Assert.Contains(name, receipt.Text, StringComparison.Ordinal);
        Assert.Contains(name, receipt.Page.Body!.TextContent, StringComparison.Ordinal);
        Assert.Empty(receipt.Page.QuerySelectorAll("img"));
        Assert.DoesNotContain("evil.example", string.Join(' ', receipt.Page.Links.Select(link => link.GetAttribute("href"))), StringComparison.Ordinal);
        Assert.DoesNotContain("Lama", receipt.Subject + receipt.Headers, StringComparison.Ordinal);
    }

    /// <summary>Anybody can type anybody's address. Whoever gets that email knows nothing of Payzo, and has to understand it all the same.</summary>
    [Fact]
    public async Task The_email_with_the_code_says_why_it_came_and_names_nobody()
    {
        foreach (var (language, why, test) in ((string, string, string)[])[("ar", "كتب أحدهم عنوان بريدك الإلكتروني هذا في بايزو", "أموال تجريبية"), ("en", "Somebody typed this address into Payzo", "test money")])
        {
            var person = await _stage.NewPersonAsync();
            person.Browser.Headers["Accept-Language"] = language;
            var address = WorkerStage.NewAddress();
            Assert.Equal((HttpStatusCode.NoContent, null), Of(await WorkerStage.AddEmailAsync(person.Browser, address)));
            var email = Assert.Single(await _stage.MailAsync(address));

            foreach (var part in (string[])[email.Text, email.Page.Body!.TextContent])
            {
                Assert.Contains(why, part, StringComparison.Ordinal);
                Assert.Contains(email.Code, part, StringComparison.Ordinal);
                Assert.Contains(test, part, StringComparison.Ordinal);
                Assert.DoesNotContain(person.Name, part, StringComparison.Ordinal);
                Assert.DoesNotContain(person.Phone[4..], part, StringComparison.Ordinal);
            }

            Assert.DoesNotContain(email.Code, email.Subject, StringComparison.Ordinal); // others can read it on a locked screen
        }
    }

    [Fact]
    public async Task Until_an_address_is_confirmed_only_the_code_goes_there_and_the_one_before_stays_in_use()
    {
        var (payer, recipient) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        var before = await _stage.GetReceiptsAsync(recipient.Browser);
        await using var later = _stage.StartServer(new FakeTimeProvider(DateTimeOffset.UtcNow.AddMinutes(1)));
        var phone = recipient.Browser.Copy(later.Http);

        var address = WorkerStage.NewAddress();
        Assert.Equal((HttpStatusCode.NoContent, null), Of(await WorkerStage.AddEmailAsync(phone, address)));
        var code = Assert.Single(await _stage.MailAsync(address)).Code;
        await _stage.PayAsync(payer, recipient, 100);
        await _stage.MailAsync(before, 2);
        var (email, added) = await WorkerStage.EmailsOfAsync(recipient.Browser);
        Assert.Equal((before, address), (email.GetProperty("address").GetString(), added.GetProperty("address").GetString()));
        Assert.Single(_stage.Mail.To(address));

        Assert.Equal((HttpStatusCode.NoContent, null), Of(await WorkerStage.TypeCodeAsync(phone, code)));
        await _stage.PayAsync(payer, recipient, 200);
        await _stage.MailAsync(address, 2);
        Assert.Equal(2, _stage.Mail.To(before).Length);
        Assert.Equal(address, (await WorkerStage.EmailsOfAsync(recipient.Browser)).Email.GetProperty("address").GetString());
    }

    /// <summary>Whoever picks up somebody's open phone can switch receipts off, and that's all: they can't have them sent elsewhere.</summary>
    [Fact]
    public async Task Receipts_can_be_switched_off_and_the_address_taken_away_without_the_PIN()
    {
        var (payer, recipient) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        Assert.Equal((HttpStatusCode.Conflict, "no-email"), Of(await SwitchAsync(true)));
        var address = await _stage.GetReceiptsAsync(recipient.Browser);

        Assert.Equal(HttpStatusCode.NoContent, (await SwitchAsync(false)).Status);
        Assert.False((await WorkerStage.EmailsOfAsync(recipient.Browser)).Email.GetProperty("getsReceipts").GetBoolean());
        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 100));
        Assert.Single(_stage.Mail.To(address));

        Assert.Equal(HttpStatusCode.NoContent, (await SwitchAsync(true)).Status);
        await _stage.PayAsync(payer, recipient, 200);
        Assert.Contains("\u20662\u2069", (await _stage.MailAsync(address, 2))[1].Subject, StringComparison.Ordinal);

        // While one waits for its code. Both go.
        await using var later = _stage.StartServer(new FakeTimeProvider(DateTimeOffset.UtcNow.AddMinutes(1)));
        var other = WorkerStage.NewAddress();
        Assert.Equal((HttpStatusCode.NoContent, null), Of(await WorkerStage.AddEmailAsync(recipient.Browser.Copy(later.Http), other)));
        var code = Assert.Single(await _stage.MailAsync(other)).Code;
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.SendAsync(HttpMethod.Delete, "/notifications/email")).Status);
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), await KindsAsync(recipient.Browser));
        Assert.Equal((HttpStatusCode.Conflict, "no-new-email"), Of(await WorkerStage.TypeCodeAsync(recipient.Browser, code)));
        await _stage.IsHandledAsync(await _stage.PayAsync(payer, recipient, 300));
        Assert.Equal((2, 1), (_stage.Mail.To(address).Length, _stage.Mail.To(other).Length));
        var customer = await _stage.AskAsync("select customer_id from accounts.sessions order by signed_in_at desc limit 1");
        Assert.Equal("0", await _stage.AskAsync(
            $"select (select count(*) from notifications.emails where customer_id = '{customer}') + (select count(*) from notifications.new_emails where customer_id = '{customer}')"));

        Task<Answer> SwitchAsync(bool isOn) => recipient.Browser.SendAsync(HttpMethod.Put, "/notifications/email/receipts", new { isOn });
    }

    /// <summary>The phone signs which address it is, so nobody can put another one in its place. A wrong PIN is tried in ApprovalTests.</summary>
    [Fact]
    public async Task With_Face_ID_somebody_approves_exactly_this_address()
    {
        var browser = await NewBrowserAsync();
        using var faceId = await browser.TurnOnFaceIdAsync();
        var (address, other) = (WorkerStage.NewAddress(), WorkerStage.NewAddress());
        var signed = faceId.Use(await browser.AskAsync("/notifications/email/options", new { address }));

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SendAsync(HttpMethod.Put, "/notifications/email", new { address = other, passkey = signed })).Status);
        signed = faceId.Use(await browser.AskAsync("/notifications/email/options", new { address }));
        Assert.Equal((HttpStatusCode.NoContent, null), Of(await browser.SendAsync(HttpMethod.Put, "/notifications/email", new { address, passkey = signed })));

        await _stage.MailAsync(address);
        Assert.Empty(_stage.Mail.To(other));
    }

    [Fact]
    public async Task A_code_has_five_tries_and_only_the_newest_one_counts()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = _stage.StartServer(clock);
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();
        var address = WorkerStage.NewAddress();
        Assert.Equal((HttpStatusCode.Conflict, "no-new-email"), Of(await WorkerStage.TypeCodeAsync(browser, Wrong)));
        await WorkerStage.AddEmailAsync(browser, address);
        var first = Assert.Single(await _stage.MailAsync(address)).Code;

        for (var tries = 1; tries <= 4; tries++)
        {
            Assert.Equal((HttpStatusCode.BadRequest, "wrong-code"), Of(await WorkerStage.TypeCodeAsync(browser, OtherThan(first))));
        }

        Assert.Equal((HttpStatusCode.BadRequest, "unusable-code"), Of(await WorkerStage.TypeCodeAsync(browser, OtherThan(first))));
        Assert.Equal((HttpStatusCode.BadRequest, "unusable-code"), Of(await WorkerStage.TypeCodeAsync(browser, first)));
        clock.Advance(TimeSpan.FromMinutes(1));
        await WorkerStage.UntilCodeIsAsync(browser, "over");

        Assert.Equal((HttpStatusCode.NoContent, null), Of(await browser.PostAsync("/notifications/email/new-code")));
        var second = (await _stage.MailAsync(address, 2))[1].Code;
        if (first != second) // once in a million
        {
            Assert.Equal((HttpStatusCode.BadRequest, "wrong-code"), Of(await WorkerStage.TypeCodeAsync(browser, first)));
        }

        // Twice at the same moment, as after a double tap: it works once.
        var both = await Task.WhenAll(WorkerStage.TypeCodeAsync(browser.Copy(), second), WorkerStage.TypeCodeAsync(browser.Copy(), second));
        Assert.Single(both, answer => answer.Status == HttpStatusCode.NoContent);
        Assert.Equal(address, (await WorkerStage.EmailsOfAsync(browser)).Email.GetProperty("address").GetString());
        Assert.Equal((HttpStatusCode.Conflict, "no-new-email"), Of(await WorkerStage.TypeCodeAsync(browser, second)));
    }

    [Fact]
    public async Task Many_guesses_at_the_same_moment_get_no_more_than_five_tries()
    {
        var browser = await NewBrowserAsync();
        var address = WorkerStage.NewAddress();
        await WorkerStage.AddEmailAsync(browser, address);
        var code = Assert.Single(await _stage.MailAsync(address)).Code;

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => WorkerStage.TypeCodeAsync(browser.Copy(), OtherThan(code))));

        Assert.Equal((4, 16), (answers.Count(answer => answer.Problem == "wrong-code"), answers.Count(answer => answer.Problem == "unusable-code")));
        Assert.Equal((HttpStatusCode.BadRequest, "unusable-code"), Of(await WorkerStage.TypeCodeAsync(browser, code)));
    }

    [Fact]
    public async Task A_code_ends_after_ten_minutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = _stage.StartServer(clock);
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();
        var address = WorkerStage.NewAddress();
        await WorkerStage.AddEmailAsync(browser, address);
        var code = Assert.Single(await _stage.MailAsync(address)).Code;

        clock.Advance(TimeSpan.FromMinutes(4));
        await browser.TouchAsync();
        clock.Advance(TimeSpan.FromMinutes(4));
        await browser.TouchAsync();
        clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(30));

        Assert.Equal((HttpStatusCode.BadRequest, "unusable-code"), Of(await WorkerStage.TypeCodeAsync(browser, code)));
        Assert.Equal("over", (await WorkerStage.EmailsOfAsync(browser)).New.GetProperty("code").GetString());
    }

    /// <summary>Otherwise Payzo would be a way to fill a stranger's mailbox.</summary>
    [Fact]
    public async Task A_person_gets_one_code_a_minute_three_a_day_for_an_address_and_five_a_day_in_all()
    {
        // In the middle of a day, so that it doesn't end meanwhile.
        var clock = new FakeTimeProvider(new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(1).AddHours(12));
        await using var copy = _stage.StartServer(clock);
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();
        var (address, other) = (WorkerStage.NewAddress(), WorkerStage.NewAddress());

        Assert.Equal(HttpStatusCode.NoContent, (await WorkerStage.AddEmailAsync(browser, address)).Status);
        await RefusedAsync(browser.PostAsync("/notifications/email/new-code"), TimeSpan.FromMinutes(1));
        await RefusedAsync(WorkerStage.AddEmailAsync(browser, other), TimeSpan.FromMinutes(1));
        for (var codes = 2; codes <= 3; codes++)
        {
            Assert.Equal(60, await WaitAsync());
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(0, await WaitAsync());
            Assert.Equal((HttpStatusCode.NoContent, null), Of(await browser.PostAsync("/notifications/email/new-code")));
        }

        // However it is written, and whatever stands behind a plus sign, it is the same mailbox.
        clock.Advance(TimeSpan.FromMinutes(1));
        await RefusedAsync(browser.PostAsync("/notifications/email/new-code"), TimeSpan.FromHours(12));
        Assert.Equal((TimeSpan.FromDays(1) - clock.GetUtcNow().TimeOfDay).TotalSeconds, await WaitAsync());
        await browser.TouchAsync();
        await RefusedAsync(WorkerStage.AddEmailAsync(browser, address.ToUpperInvariant().Replace("@", "+1@", StringComparison.Ordinal)), TimeSpan.FromHours(12));

        Assert.Equal((HttpStatusCode.NoContent, null), Of(await WorkerStage.AddEmailAsync(browser, other)));
        clock.Advance(TimeSpan.FromMinutes(1));
        await browser.TouchAsync();
        Assert.Equal((HttpStatusCode.NoContent, null), Of(await browser.PostAsync("/notifications/email/new-code")));
        clock.Advance(TimeSpan.FromMinutes(1));
        await RefusedAsync(WorkerStage.AddEmailAsync(browser, WorkerStage.NewAddress()), TimeSpan.FromHours(12));

        // What the app says about it, before anybody asks too early.
        async Task<int> WaitAsync() => (await WorkerStage.EmailsOfAsync(browser)).New.GetProperty("askAgainInSeconds").GetInt32();

        static async Task RefusedAsync(Task<Answer> asked, TimeSpan atMost)
        {
            var answer = await asked;
            Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-email-codes"), Of(answer));
            Assert.InRange(int.Parse(answer.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture), 1, atMost.TotalSeconds);
        }
    }

    /// <summary>
    /// A family can share a mailbox. And whoever asks for a code can't find out whether others have asked for the same address: when that has got
    /// all codes of its day, everything looks as if one more had gone out, with a stopwatch too.
    /// </summary>
    [Fact]
    public async Task Several_people_can_use_one_address_and_nobody_learns_of_the_others()
    {
        var (known, unknown) = (WorkerStage.NewAddress(), WorkerStage.NewAddress());
        for (var people = 1; people <= 3; people++)
        {
            await _stage.GetReceiptsAsync(await NewBrowserAsync(), known);
        }

        var now = DateTimeOffset.UtcNow;
        var seen = await WhatSomebodySeesAsync(known);
        Assert.Equal(await WhatSomebodySeesAsync(unknown), seen);
        Assert.Contains("\"onItsWay\"", seen[1], StringComparison.Ordinal);
        Assert.Contains("\"sent\"", seen[2], StringComparison.Ordinal);
        Assert.Equal((2, 3), (_stage.Mail.To(unknown).Length, _stage.Mail.To(known).Length));

        async Task<string[]> WhatSomebodySeesAsync(string address)
        {
            var clock = new FakeTimeProvider(now);
            await using var copy = _stage.StartServer(clock);
            var browser = new Browser(copy.Http);
            await browser.SignUpWithNewNumberAsync();
            var seen = new List<string>();

            Note(await WorkerStage.AddEmailAsync(browser, address));
            await _stage.CodesAreHandledAsync();
            Note(await browser.GetAsync("/notifications")); // the worker is done, and that isn't said yet: to send none takes less time than to send one
            clock.Advance(TimeSpan.FromSeconds(15));
            Note(await browser.GetAsync("/notifications"));
            for (var tries = 1; tries <= 6; tries++)
            {
                Note(await WorkerStage.TypeCodeAsync(browser, Wrong)); // once in a million it is right
            }

            Note(await browser.GetAsync("/notifications"));
            clock.Advance(TimeSpan.FromMinutes(1));
            Note(await browser.PostAsync("/notifications/email/new-code"));
            await _stage.CodesAreHandledAsync();
            return [.. seen];

            // An error has the number of its trace in it, which is never the same.
            void Note(Answer answer) => seen.Add($"{answer.Status} {answer.Problem ?? answer.Text.Replace(address, "the address", StringComparison.Ordinal)}");
        }
    }

    /// <summary>
    /// The person takes the address away while the code for it is just being checked on another phone. Whoever is first, no address stays that
    /// they have taken away.
    /// </summary>
    [Fact]
    public async Task Taking_an_address_away_wins_against_its_confirmation_at_the_same_moment()
    {
        var browser = await NewBrowserAsync();
        await WorkerStage.AddEmailAsync(browser, WorkerStage.NewAddress());
        var customer = await _stage.AskAsync("select customer_id from accounts.sessions order by signed_in_at desc limit 1");
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server.OwnerOfEverything) { Database = _stage.Name }.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        // What a server does when the code is right, up to the moment before it is saved.
        await using var confirms = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            $"""
            delete from notifications.new_emails where customer_id = '{customer}';
            insert into notifications.emails (customer_id, address, confirmed_at) values ('{customer}', 'encrypted', now());
            """,
            connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        var takesAway = browser.SendAsync(HttpMethod.Delete, "/notifications/email");
        await WorkerStage.UntilAsync(
            async () => await _stage.AskAsync("select count(*) from pg_stat_activity where datname = current_database() and usename = 'payzo_app' and wait_event_type = 'Lock'") == "1",
            () => Task.FromResult("The server doesn't wait."));
        await confirms.CommitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, (await takesAway).Status);
        Assert.Equal("0", await _stage.AskAsync($"select count(*) from notifications.emails where customer_id = '{customer}'"));
    }

    /// <summary>Somebody has mistyped the new one, or has thought better of it. Their receipts go on.</summary>
    [Fact]
    public async Task The_address_that_waits_can_be_taken_away_alone()
    {
        var (payer, recipient) = (await _stage.NewPersonAsync(), await _stage.NewPersonAsync());
        var address = await _stage.GetReceiptsAsync(recipient.Browser);
        await using var later = _stage.StartServer(new FakeTimeProvider(DateTimeOffset.UtcNow.AddMinutes(1)));
        var other = WorkerStage.NewAddress();
        Assert.Equal((HttpStatusCode.NoContent, null), Of(await WorkerStage.AddEmailAsync(recipient.Browser.Copy(later.Http), other)));
        var code = Assert.Single(await _stage.MailAsync(other)).Code;

        Assert.Equal((HttpStatusCode.NoContent, null), Of(await recipient.Browser.SendAsync(HttpMethod.Delete, "/notifications/email/new")));

        var (email, added) = await WorkerStage.EmailsOfAsync(recipient.Browser);
        Assert.Equal((address, JsonValueKind.Null), (email.GetProperty("address").GetString(), added.ValueKind));
        Assert.Equal((HttpStatusCode.Conflict, "no-new-email"), Of(await WorkerStage.TypeCodeAsync(recipient.Browser, code)));
        await _stage.PayAsync(payer, recipient, 100);
        await _stage.MailAsync(address, 2);
        Assert.Single(_stage.Mail.To(other));

        // Once more there is nothing to take away, and that is fine.
        Assert.Equal((HttpStatusCode.NoContent, null), Of(await recipient.Browser.SendAsync(HttpMethod.Delete, "/notifications/email/new")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("somebody")]
    [InlineData("somebody@")]
    [InlineData("@mail.example")]
    [InlineData("somebody@localhost")]
    [InlineData("somebody@[10.0.0.1]")]
    [InlineData("somebody@10.0.0.1")]
    [InlineData("somebody@mail..example")]
    [InlineData("somebody@-mail.example")]
    [InlineData("Somebody <somebody@mail.example>")]
    [InlineData("<somebody@mail.example>")]
    [InlineData("somebody@mail.example (me)")]
    [InlineData("somebody@mail.example, else@mail.example")]
    [InlineData("somebody@mail.example;else@mail.example")]
    [InlineData("all: somebody@mail.example;")]
    [InlineData("somebody@mail.example\r\nBcc: else@mail.example")]
    [InlineData("somebody@mail.example\nBcc: else@mail.example")]
    [InlineData("somebody@mail.example>\r\nRCPT TO:<else@mail.example")]
    [InlineData("\"some\r\nBcc: else@mail.example\r\nX: \"@mail.example")]
    [InlineData("some\0body@mail.example")]
    [InlineData("سامر@mail.example")] // it needs SMTPUTF8 on every server on the way
    // Other ways to write somebody@mail.example, or one that nobody has. Each would have three codes a day of its own.
    [InlineData("\"somebody\"@mail.example")]
    [InlineData("\"some\\body\"@mail.example")]
    [InlineData("\"some body\"@mail.example")]
    [InlineData("some.\"body\"@mail.example")]
    [InlineData("\"some body\"7@mail.example")]
    [InlineData("somebody@mail.example\u3002")]
    // Nobody sees what is in there, and production would read another domain than a developer's computer.
    [InlineData("somebody@ma\u200Eil.example")]
    [InlineData("somebody@ma\u200Dil.example")]
    public async Task What_is_not_exactly_one_address_is_refused(string address)
    {
        var browser = await NewBrowserAsync();

        Assert.Equal((HttpStatusCode.BadRequest, "invalid-email"), Of(await WorkerStage.AddEmailAsync(browser, address)));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid-email"), Of(await browser.PostAsync("/notifications/email/options", new { address })));
        Assert.Equal(JsonValueKind.Null, (await WorkerStage.EmailsOfAsync(browser)).New.ValueKind);
    }

    /// <param name="typed">With # for a number that no other test has.</param>
    /// <param name="sent">Where the email goes.</param>
    [Theory]
    [InlineData("o'neil+payzo#@mail.example", "o'neil+payzo#@mail.example")]
    [InlineData("Some.Body#@Mail.Example", "Some.Body#@Mail.Example")]
    [InlineData("  somebody#@mail.example ", "somebody#@mail.example")]
    [InlineData("\u200Fsomebody#@mail.example\u200B", "somebody#@mail.example")] // what a phone in Arabic adds, and nobody sees
    [InlineData("somebody#@مثال.example", "somebody#@xn--mgbh0fb.example")]
    public async Task Every_way_to_write_one_address_works(string typed, string sent)
    {
        var (browser, number) = (await NewBrowserAsync(), $"{Random.Shared.Next()}");
        typed = typed.Replace("#", number, StringComparison.Ordinal);

        var answer = await WorkerStage.AddEmailAsync(browser, typed);

        sent = sent.Replace("#", number, StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.NoContent, null), Of(answer));
        Assert.Equal(sent, Assert.Single(await _stage.MailAsync(sent)).Header("To"));
        Assert.Equal(sent, (await WorkerStage.EmailsOfAsync(browser)).New.GetProperty("address").GetString());
    }

    [Fact]
    public async Task An_address_has_at_most_254_letters()
    {
        var browser = await NewBrowserAsync();
        var domain = string.Join('.', Enumerable.Repeat(new string('d', 60), 3)) + ".example";

        Assert.Equal("invalid-email", (await WorkerStage.AddEmailAsync(browser, new string('a', 255 - domain.Length - 1) + "@" + domain)).Problem);
        Assert.Null((await WorkerStage.AddEmailAsync(browser, new string('a', 254 - domain.Length - 1) + "@" + domain)).Problem);
    }

    /// <summary>
    /// Whoever steals the database, or reads Kafka, a log or a trace, finds neither an address nor a code, and can't even tell that two people
    /// have the same one.
    /// </summary>
    [Fact]
    public async Task An_address_and_its_code_are_nowhere_in_plain_text()
    {
        var traced = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => traced.Enqueue($"{activity.DisplayName} {string.Join(' ', activity.TagObjects.Select(tag => tag.Value))} {string.Join(' ', activity.Events.SelectMany(one => one.Tags).Select(tag => tag.Value))}"),
        };
        ActivitySource.AddActivityListener(listener);
        var (one, other) = (await NewBrowserAsync(), await NewBrowserAsync());
        var (address, waiting) = (WorkerStage.NewAddress(), WorkerStage.NewAddress());
        await _stage.GetReceiptsAsync(one, address);
        await _stage.GetReceiptsAsync(other, address);
        var third = await NewBrowserAsync();
        await WorkerStage.AddEmailAsync(third, waiting);
        var code = Assert.Single(await _stage.MailAsync(waiting)).Code;
        await WorkerStage.TypeCodeAsync(third, OtherThan(code));

        var tables = await _stage.AskAsync(
            """
            select string_agg(format('select %L || to_jsonb(t)::text as line from %I.%I t', tablename || ' ', schemaname, tablename), ' union all ')
            from pg_tables where schemaname not in ('pg_catalog', 'information_schema')
            """);
        string[] kept =
        [
            await _stage.AskAsync($"select string_agg(line, E'\n') from ({tables}) all_rows"), .. await server.ReadAllOfRedisAsync(), .. _stage.Log.All, .. traced,
        ];

        Assert.Contains("email-code-wanted", kept[0], StringComparison.Ordinal);
        foreach (var secret in (string[])[address, address.Split('@')[0], waiting, waiting.Split('@')[0], Convert.ToBase64String(Encoding.UTF8.GetBytes(waiting))])
        {
            Assert.DoesNotContain(kept, text => text.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }

        Assert.Equal("CodeId CustomerId", await _stage.AskAsync(
            """select string_agg(distinct key, ' ') from events.published, json_object_keys("Content"::json -> 'Value') key where "Name" like '%email-code-wanted'"""));
        Assert.DoesNotContain($"\"{code}\"", kept[0], StringComparison.Ordinal);
        Assert.Matches("\"code_hash\": \"[0-9A-F]{64}\"", kept[0]);
        Assert.Equal("0", await _stage.AskAsync("select count(*) from (select address from notifications.emails group by address having count(*) > 1) same"));
    }

    [Fact]
    public async Task Adding_an_address_changes_nothing_about_who_is_signed_in()
    {
        var browser = await NewBrowserAsync();
        const string sessions = "select string_agg(concat_ws(' ', id, key_hash, signed_in_at), ' ') from accounts.sessions where customer_id = (select customer_id from accounts.sessions order by signed_in_at desc limit 1)";
        var (before, cookies) = (await _stage.AskAsync(sessions), browser.Cookies.ToDictionary());

        await _stage.GetReceiptsAsync(browser);

        Assert.Equal(before, await _stage.AskAsync(sessions));
        Assert.Equal(cookies, browser.Cookies);
    }

    private static (HttpStatusCode Status, string? Problem) Of(Answer answer) => (answer.Status, answer.Problem);

    private static async Task<(JsonValueKind Email, JsonValueKind New)> KindsAsync(Browser browser)
    {
        var (email, added) = await WorkerStage.EmailsOfAsync(browser);
        return (email.ValueKind, added.ValueKind);
    }

    /// <summary>Somebody without a bank account.</summary>
    private async Task<Browser> NewBrowserAsync()
    {
        var browser = new Browser(_stage.Server.Http);
        await browser.SignUpWithNewNumberAsync();
        return browser;
    }

    private static string OtherThan(string code) => code == Wrong ? "000001" : Wrong;

    /// <summary>As the app writes it (<c>PaymentNumber</c> in facts.tsx).</summary>
    private static string InGroups(Guid payment) => string.Join(' ', payment.ToString("N").Chunk(4).Select(group => new string(group)));

    /// <summary>When a payment was approved, as people in Syria say it. This computer knows their time, and the server's image doesn't.</summary>
    private async Task<string> InSyriaAsync(Guid payment, bool english = false)
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(long.Parse(
            await _stage.AskAsync($"select floor(extract(epoch from approved_at)) from payments.payments where id = '{payment}'"), System.Globalization.CultureInfo.InvariantCulture));
        var there = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById("Asia/Damascus"));
        string[] months = english
            ? ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"]
            : ["كانون الثاني", "شباط", "آذار", "نيسان", "أيار", "حزيران", "تموز", "آب", "أيلول", "تشرين الأول", "تشرين الثاني", "كانون الأول"];
        return $"{there.Day} {months[there.Month - 1]} {there.Year}{(english ? "," : "،")} {there:HH:mm}";
    }
}
