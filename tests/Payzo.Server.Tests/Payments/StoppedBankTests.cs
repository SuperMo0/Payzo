using System.Net;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Somebody stops a bank: from now on, its connection counts as one that hasn't shown all seven rules (ADR 0008). Nothing new goes out, neither
/// from an account there nor to one, and nobody reads that money arrives there. What has gone out already goes on, and only the banks say how
/// it ends. In these tests each bank has a connection of its own.
/// </summary>
public sealed class StoppedBankTests(PayzoServer server)
{
    /// <summary>The connection of the bank <c>jasmine</c>, where the payer has their account.</summary>
    private const int PayersBank = 0;

    /// <summary>That of <c>cloud</c>, where the recipient has theirs.</summary>
    private const int RecipientsBank = 1;

    private const long AllMoney = 25_000_000;

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>What somebody changes in the settings to stop a bank.</summary>
    private static (string Name, string Value) Stops(int gateway) => ($"Banks:Gateways:{gateway}:KeepsRules:RemembersPayments", "false");

    /// <summary>It was approved, and then the bank was stopped. Nobody has to ask a bank to know that no money has left.</summary>
    [Theory]
    [InlineData(PayersBank)]
    [InlineData(RecipientsBank)]
    public async Task A_payment_that_never_went_out_ends_without_moving_money(int gateway)
    {
        await using var stage = Stage.Build(server, apart: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);

        await using var after = stage.StartAgain(settings: Stops(gateway));
        Assert.Equal("refused", await after.TurnAsync(payment));

        Assert.Equal((0, 0), (stage.Messenger.AllOrders.Length, stage.Messenger.AllQuestions.Length));
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
        Assert.Equal(
            ["sending: bank/jasmine/pending -75000, bank/cloud/pending +75000", "refused: bank/jasmine/pending +75000, bank/cloud/pending -75000"], await stage.LedgerAsync(payment));
        // It isn't the word of a bank, so it isn't "the bank gave none". And it is the same for both, so it doesn't say which one it was.
        Assert.Equal("notSentByPayzo", (await after.Here(payer).Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
    }

    /// <summary>
    /// The instruction went out, and nobody has heard an answer: the bank may have paid or not. It isn't sent again. Payzo asks, and says nothing
    /// before the bank does.
    /// </summary>
    [Theory]
    [InlineData(PayersBank)]
    [InlineData(RecipientsBank)]
    public async Task A_payment_that_may_have_gone_out_is_asked_about_and_never_called_refused(int gateway)
    {
        await using var stage = Stage.Build(server, apart: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.AnswerLost, Messenger.Lost);
        Assert.Equal("sending", await stage.TurnAsync(payment));

        await using var after = stage.StartAgain(settings: Stops(gateway));
        stage.Messenger.Orders = Messenger.Through;
        Assert.Equal("sending", await after.TurnAsync(payment, 2 * Second));
        Assert.Equal("checking", await after.TurnAsync(payment, 10 * Second));
        Assert.Equal((1, 3), (stage.Messenger.AllOrders.Length, stage.Messenger.AllQuestions.Length));

        stage.Messenger.Questions = Messenger.Through;
        Assert.Equal("completed", await after.TurnAsync(payment, Minute));
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
        Assert.Equal(("sending checking completed", ""), (await stage.StepsAsync(payment), await stage.ReportsAsync(payment)));
    }

    /// <summary>
    /// The instruction went out and got lost, and the payer's bank says that it doesn't know the payment. From a bank that was stopped, that
    /// proves nothing: perhaps it was stopped because it says so about money that still moves. So nobody reads "not sent" and pays again,
    /// and people are told. Once the bank is allowed again, its word counts again.
    /// </summary>
    [Fact]
    public async Task A_stopped_bank_that_does_not_know_a_payment_ends_nothing_until_it_is_allowed_again()
    {
        await using var stage = Stage.Build(server, apart: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = Messenger.Lost;
        Assert.Equal("sending", await stage.TurnAsync(payment));

        await using (var after = stage.StartAgain(settings: Stops(PayersBank)))
        {
            Assert.Equal("checking", await after.TurnAsync(payment, 16 * Minute)); // usually, "I don't know it" counts after 15
            Assert.Equal("NoAnswer", await stage.ReportsAsync(payment));
            Assert.Equal("checking", await after.TurnAsync(payment, TimeSpan.FromDays(2)));
        }

        Assert.Equal("refused", await stage.TurnAsync(payment, TimeSpan.FromHours(1)));
        Assert.Equal(("sending checking refused", 1), (await stage.StepsAsync(payment), stage.Messenger.AllOrders.Length));
        await payer.Browser.UnlockAsync(); // time has passed for this phone too
        Assert.Equal("bankNotReached", (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>Whether the payer's bank ever had it, the recipient's bank has no say in. So if only that one is stopped, the payment ends as usual.</summary>
    [Fact]
    public async Task What_the_payers_bank_does_not_know_counts_also_when_the_other_bank_is_stopped()
    {
        await using var stage = Stage.Build(server, apart: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = Messenger.Lost;
        Assert.Equal("sending", await stage.TurnAsync(payment));

        await using var after = stage.StartAgain(settings: Stops(RecipientsBank));

        Assert.Equal("refused", await after.TurnAsync(payment, 16 * Minute));
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>
    /// While new settings go out, a copy of the server with the old ones still runs. Its instruction is on its way at the very moment in which
    /// the new copy looks at the same payment.
    /// </summary>
    [Fact]
    public async Task What_another_copy_is_just_sending_is_not_called_refused()
    {
        await using var stage = Stage.Build(server, apart: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        await using var after = stage.StartAgain(settings: Stops(RecipientsBank));
        string? seen = null;
        stage.Messenger.Orders = async (bring, _) =>
        {
            seen = await after.TurnAsync(payment, 10 * Second); // the bank doesn't know it yet
            return await bring();
        };

        await stage.TurnAsync(payment);

        Assert.Equal(("checking", 1), (seen, stage.Messenger.AllOrders.Length));
        Assert.Equal("completed", await after.TurnAsync(payment, Minute));
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>
    /// The new copy has read that nothing went out yet. Before it can write down that nothing will, the old copy sends. Only one of the two can
    /// be written, so the new copy asks the bank like everybody else.
    /// </summary>
    [Fact]
    public async Task What_another_copy_sends_right_before_the_refusal_is_not_called_refused()
    {
        // Long enough for the old copy to get its turn while the person still reads "sending".
        var slowly = ("Banks:Gateways:0:Times:ClearAnswerWithin", "00:02:00");
        await using var stage = Stage.Build(server, apart: true, settings: slowly);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Questions = Messenger.Lost;
        var banks = new BanksInBetween
        {
            BeforeSending = async () =>
            {
                Assert.Equal("sending", await stage.TurnAsync(payment, Minute));
                stage.Messenger.Questions = Messenger.Through;
            },
        };
        await using var after = stage.StartAgain(banks, slowly, Stops(RecipientsBank));

        Assert.Equal("completed", await after.TurnAsync(payment));

        Assert.Equal(("sending completed", 1), (await stage.StepsAsync(payment), stage.Messenger.AllOrders.Length));
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>The other way round: the new copy was faster, and the payer has read that nothing left. So the old one must not send any more.</summary>
    [Fact]
    public async Task What_was_called_refused_is_not_sent_by_a_copy_with_the_old_settings()
    {
        var banks = new BanksInBetween();
        await using var stage = Stage.Build(server, apart: true, banks: banks);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        await using var after = stage.StartAgain(settings: Stops(RecipientsBank));
        banks.BeforeSending = async () => Assert.Equal("refused", await after.TurnAsync(payment, Minute));

        Assert.Equal("refused", await stage.TurnAsync(payment));

        Assert.Null(banks.BeforeSending); // the old copy really was about to send it
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>
    /// Between looking and approving, a bank was stopped. The payer reads what is true: about their own bank all of it, and about the recipient
    /// only that they can't get money now, as before they looked.
    /// </summary>
    [Theory]
    [InlineData(PayersBank, HttpStatusCode.Conflict, "bank-without-payments")]
    [InlineData(RecipientsBank, HttpStatusCode.NotFound, "not-on-payzo")]
    public async Task Whoever_approves_after_a_bank_was_stopped_reads_what_is_true(int gateway, HttpStatusCode status, string problem)
    {
        await using var stage = Stage.Build(server, apart: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var intent = await payer.IntentAsync(recipient, 75_000);

        await using var after = stage.StartAgain(settings: Stops(gateway));
        var refused = await after.Here(payer).ApproveAsync(intent);

        Assert.Equal((status, problem), (refused.Status, refused.Problem));
        Assert.Equal("0", await stage.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
        Assert.Equal(problem, (await after.Here(payer).PrepareAsync(recipient.Phone, 75_000)).Problem);
    }

    /// <summary>Nobody can pay this person, so nothing may tell them that money arrives in this account, and nobody can choose it for that.</summary>
    [Fact]
    public async Task An_account_at_a_stopped_bank_never_receives()
    {
        await using var stage = Stage.Build(server, apart: true, settings: Stops(RecipientsBank));
        var (payer, person) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));

        var only = Assert.Single(await person.Browser.ShownAccountsAsync());
        Assert.Equal((false, false), (only.Receives, only.CanReceive));
        Assert.Equal("not-on-payzo", (await payer.PrepareAsync(person.Phone, 75_000)).Problem);
        foreach (var refused in (Answer[])[await person.Browser.ReceiveAtAsync(only.Id), await person.Browser.PostAsync("/receiving-account/options", new { account = only.Id })])
        {
            Assert.Equal((HttpStatusCode.Conflict, "account-cannot-receive"), (refused.Status, refused.Problem));
        }

        // Whoever links one where money can arrive gets it there from then on (ADR 0004), and one more at the stopped bank takes nothing away.
        Assert.Equal([(false, false), (true, true)], Receiving(await person.Browser.LinkAtAsync(server.Bank, "jasmine")));
        Assert.Equal([(false, false), (true, true), (false, false)], Receiving(await person.Browser.LinkAtAsync(server.Bank, "cloud")));
        Assert.Equal("account-cannot-receive", (await person.Browser.ReceiveAtAsync(only.Id)).Problem);
        Assert.Equal("completed", await stage.TurnAsync(await payer.PayAsync(person, 75_000)));
        Assert.Equal(AllMoney, await stage.MoneyAsync(person)); // it isn't in the first one
    }

    /// <summary>
    /// The bank where money arrives was stopped, and the person has another account that could get it. Payzo doesn't choose that by itself: the
    /// name that payers see goes with it. If the bank comes back first, everything is as it was.
    /// </summary>
    [Fact]
    public async Task Nobody_but_the_person_chooses_another_account_when_a_bank_is_stopped()
    {
        await using var stage = Stage.Build(server, apart: true);
        var (payer, person) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var accounts = await person.Browser.LinkAtAsync(server.Bank, "jasmine");
        Assert.Equal([(true, true), (false, true)], Receiving(accounts));

        await using var after = stage.StartAgain(settings: Stops(RecipientsBank));
        var phone = after.Here(person).Browser;
        Assert.Equal([(false, false), (false, true)], Receiving(await phone.ShownAccountsAsync()));
        Assert.Equal("not-on-payzo", (await after.Here(payer).PrepareAsync(person.Phone, 75_000)).Problem);
        Assert.Equal([(true, true), (false, true)], Receiving(await person.Browser.ShownAccountsAsync())); // as before, where the bank isn't stopped

        // Taking the stopped one away leaves only one that could get money. That still has to be their choice.
        var silent = await phone.RemoveAsync(accounts[0].Id);
        Assert.Equal((HttpStatusCode.Conflict, "choose-receiving-account"), (silent.Status, silent.Problem));
        Assert.Equal(HttpStatusCode.NoContent, (await phone.RemoveAsync(accounts[0].Id, receiveAt: accounts[1].Id)).Status);
        Assert.Equal([(true, true)], Receiving(await phone.ShownAccountsAsync()));
        Assert.Equal(HttpStatusCode.Created, (await after.Here(payer).PrepareAsync(person.Phone, 75_000)).Status);
    }

    /// <summary>
    /// Nobody is kept from removing an account because those that are left can't get money. The database wants one of them in the place of the
    /// receiving account all the same. But nobody has chosen that one, so when its bank is back, money still arrives nowhere until the
    /// person says where.
    /// </summary>
    [Fact]
    public async Task An_account_can_be_removed_when_no_other_one_can_receive_and_nobody_chooses_for_the_person()
    {
        await using var stage = Stage.Build(server, apart: true, settings: Stops(RecipientsBank));
        var (payer, person) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("jasmine"));
        var accounts = await person.Browser.LinkAtAsync(server.Bank, "cloud", "cloud", "cloud");
        Assert.Equal([(true, true), (false, false), (false, false), (false, false)], Receiving(accounts));

        foreach (var refused in (Answer[])[
            await person.Browser.RemoveAsync(accounts[0].Id, receiveAt: accounts[1].Id),
            await person.Browser.PostAsync("/account-removals/options", new { account = accounts[0].Id, receiveAt = accounts[1].Id })])
        {
            Assert.Equal((HttpStatusCode.Conflict, "account-cannot-receive"), (refused.Status, refused.Problem));
        }

        var intent = await payer.IntentAsync(person, 75_000);

        // The second one goes too, whichever of the three has the place by then.
        Assert.Equal(HttpStatusCode.NoContent, (await person.Browser.RemoveAsync(accounts[0].Id)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await person.Browser.RemoveAsync(accounts[1].Id)).Status);
        Assert.Equal([(false, false), (false, false)], Receiving(await person.Browser.ShownAccountsAsync()));

        await using var back = stage.StartAgain();
        var phone = back.Here(person).Browser;
        Assert.Equal([(false, true), (false, true)], Receiving(await phone.ShownAccountsAsync()));
        Assert.All(await phone.ShownAccountsAsync(), account => Assert.False(account.IsChosen));
        Assert.Equal("not-on-payzo", (await back.Here(payer).ApproveAsync(intent)).Problem); // it isn't "another account": there is none
        Assert.Equal("not-on-payzo", (await back.Here(payer).PrepareAsync(person.Phone, 75_000)).Problem);

        foreach (var chosen in accounts[2..])
        {
            Assert.Equal("0", await ChoicesOnRecordAsync(chosen));
            Assert.Equal(HttpStatusCode.NoContent, (await phone.ReceiveAtAsync(chosen.Id)).Status);
            Assert.Equal(chosen.Id, Assert.Single(await phone.ShownAccountsAsync(), account => account.Receives).Id);
            Assert.Equal("1", await ChoicesOnRecordAsync(chosen));
        }

        Assert.Equal(HttpStatusCode.Created, (await back.Here(payer).PrepareAsync(person.Phone, 75_000)).Status);

        Task<string> ChoicesOnRecordAsync(ShownAccount account) =>
            stage.AskAsync($"select count(*) from admin.audit_records where what = 'receiving-account-changed' and details::text like '%{account.Id}%'");
    }

    /// <summary>
    /// Money should arrive at a stopped bank, and the person has two others. Removing one of these changes nothing about that, so nobody asks,
    /// and once the bank is back, it arrives where they have chosen.
    /// </summary>
    [Fact]
    public async Task Removing_an_account_that_nobody_chose_leaves_the_choice_as_it_is()
    {
        await using var stage = Stage.Build(server, apart: true);
        var person = await stage.NewPersonAsync("cloud");
        var accounts = await person.Browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");

        await using var after = stage.StartAgain(settings: Stops(RecipientsBank));
        var phone = after.Here(person).Browser;
        Assert.Equal([true, false, false], (await phone.ShownAccountsAsync()).Select(account => account.IsChosen));
        Assert.Equal(HttpStatusCode.NoContent, (await phone.RemoveAsync(accounts[1].Id)).Status);

        Assert.Equal([(false, false), (false, true)], Receiving(await phone.ShownAccountsAsync()));
        Assert.Equal([(true, true), (false, true)], Receiving(await person.Browser.ShownAccountsAsync()));
    }

    private static IEnumerable<(bool Receives, bool CanReceive)> Receiving(ShownAccount[] accounts) => accounts.Select(account => (account.Receives, account.CanReceive));
}
