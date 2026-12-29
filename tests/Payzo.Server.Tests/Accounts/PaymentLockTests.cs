using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Five wrong PINs lock payments until there is a new one. And nobody can turn that against the owner for ever: neither with
/// a stolen phone, nor with its SIM card, nor with a copy of its cookie. The rules are in ADR 0003. These tests ask the part
/// that checks the PIN of a payment, and <c>PayTests</c> asks the endpoint.
/// </summary>
public sealed class PaymentLockTests(PayzoServer server) : IAsyncLifetime
{
    private const string Wrong = "999111";
    private const string NewPin = "730264";
    private const string Approved = "approved";

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private PayzoServer.RunningServer _copy = null!;
    private Browser _phone = null!;
    private string _number = null!;
    private Guid _customer;

    public async ValueTask InitializeAsync()
    {
        _copy = server.Start(_clock);
        _phone = new Browser(_copy.Http);
        _number = await _phone.SignUpWithNewNumberAsync();
        _customer = await server.IdOfAsync(_number);
    }

    public ValueTask DisposeAsync() => _copy.DisposeAsync();

    [Fact]
    public async Task Five_wrong_PINs_lock_payments_until_there_is_a_new_PIN()
    {
        Assert.Equal(Approved, await PayAsync());

        // Wherever they were typed, they count together: two while signing in, one on another phone, and two on this one, where a
        // payment is one of the places.
        await (await SignInOnNewPhoneAsync()).UnlockAsync(Wrong);
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        await other.SignInAsync(Wrong);
        await other.SignInAsync(Wrong);
        await _phone.UnlockAsync(Wrong);
        Assert.Equal("", await WhyNotAsync());
        Assert.Equal("wrong-pin", await PayAsync(Wrong));

        // Not only for the time of the pause, and not even for the right PIN.
        Assert.Equal(("payments-locked", "payments-locked"), (await WhyNotAsync(), await PayAsync()));
        _clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
        Assert.Equal(("payments-locked", "payments-locked"), (await WhyNotAsync(), await PayAsync()));

        // As many were typed here as while signing in. So it is signing in that has used up its tries, and this phone pays again.
        await ChangePinAsync(_phone);
        Assert.Equal(("", Approved), (await WhyNotAsync(), await PayAsync(NewPin)));
    }

    [Fact]
    public async Task The_right_PIN_gives_all_five_tries_back()
    {
        for (var i = 0; i < 3; i++)
        {
            for (var wrong = 0; wrong < 4; wrong++)
            {
                Assert.Equal("wrong-pin", await PayAsync(Wrong));
            }

            Assert.Equal(Approved, await PayAsync());
            _clock.Advance(TimeSpan.FromMinutes(1)); // ten PINs a minute
        }
    }

    /// <summary>While payments are locked, a payment is no place to go on guessing the PIN.</summary>
    [Fact]
    public async Task A_locked_payment_says_nothing_about_the_PIN()
    {
        await TypeWrongPinsAsync(_phone);
        _clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(("payments-locked", "payments-locked"), (await PayAsync(Wrong), await PayAsync()));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status); // it didn't count, so there is no new pause
    }

    [Fact]
    public async Task Somebody_with_a_stolen_phone_locks_payments_once_and_never_again()
    {
        var stolen = _phone;
        var owner = await SignInOnNewPhoneAsync();

        // Also at the same moment, there are only five.
        var guesses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => stolen.Copy().UnlockAsync(Wrong)));
        Assert.Equal(5, guesses.Count(guess => guess.Problem == "wrong-pin"));
        Assert.Equal("payments-locked", await PayAsync(phone: 1));
        _clock.Advance(TimeSpan.FromMinutes(15));
        await owner.UnlockAsync();
        await ChangePinAsync(owner);

        // From now on, the thief makes only the stolen phone wait, longer each time. The owner does nothing meanwhile that would
        // give any tries back.
        foreach (var minutes in (int[])[30, 60, 120, 240, 480, 960, 1440, 1440])
        {
            Assert.Equal("wrong-pin", (await stolen.UnlockAsync(Wrong)).Problem);
            var next = await stolen.UnlockAsync(Wrong);
            Assert.Equal(("too-many-pins", $"{minutes * 60}"), (next.Problem, next.RetryAfter));
            Assert.Equal("", await WhyNotAsync(phone: 1));
            _clock.Advance(TimeSpan.FromMinutes(minutes));
        }

        Assert.Equal("wrong-pin", (await stolen.UnlockAsync(Wrong)).Problem); // a moment ago, and the owner doesn't notice
        Assert.Equal(Approved, await PayAsync(NewPin, phone: 1));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.UnlockAsync(NewPin)).Status);
        await SignInOnNewPhoneAsync(NewPin);
    }

    /// <summary>
    /// Somebody with the SIM card gets the codes, and types the PIN where people sign in. There is no session there, so signing
    /// in counts like one more phone.
    /// </summary>
    [Fact]
    public async Task Somebody_who_gets_the_codes_locks_payments_once_and_never_again()
    {
        var owner = _phone;
        var thief = await ProveOnNewPhoneAsync();

        // Also at the same moment, there are only five.
        var guesses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => thief.Copy().SignInAsync(Wrong)));
        Assert.Equal(5, guesses.Count(guess => guess.Problem == "wrong-pin"));
        Assert.Equal("payments-locked", await PayAsync());
        _clock.Advance(TimeSpan.FromMinutes(15));
        await owner.UnlockAsync();
        await ChangePinAsync(owner);

        // From now on, only signing in has to wait. The owner's phone goes on and pays.
        foreach (var minutes in (int[])[30, 60, 120, 240, 480, 960, 1440, 1440])
        {
            thief = await ProveOnNewPhoneAsync();
            Assert.Equal("wrong-pin", (await thief.SignInAsync(Wrong)).Problem);
            var next = await thief.SignInAsync(Wrong);
            Assert.Equal(("too-many-pins", $"{minutes * 60}"), (next.Problem, next.RetryAfter));
            Assert.Equal("", await WhyNotAsync());
            Assert.Equal(HttpStatusCode.NoContent, (await owner.UnlockAsync(NewPin)).Status);
            _clock.Advance(TimeSpan.FromMinutes(minutes));
        }

        Assert.Equal(Approved, await PayAsync(NewPin));
        // The right PIN gives signing in its tries back, but not the power to lock payments. Another new PIN doesn't either.
        await SignInOnNewPhoneAsync(NewPin);
        await owner.UnlockAsync(NewPin);
        await ChangePinAsync(owner, from: NewPin, to: Browser.Pin);
        thief = await ProveOnNewPhoneAsync();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("wrong-pin", (await thief.SignInAsync(Wrong)).Problem);
        }

        Assert.Equal("", await WhyNotAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await owner.UnlockAsync()).Status);
    }

    /// <summary>
    /// Somebody has the phone and its SIM card. After five wrong ones on the phone they go on where people sign in. Each place waits
    /// for what was typed there, and longer each time. The owner's other phone waits for the first 15 minutes, and never again.
    /// </summary>
    [Fact]
    public async Task While_payments_are_locked_a_wrong_PIN_pauses_only_the_place_where_it_was_typed()
    {
        var owner = await SignInOnNewPhoneAsync();
        await TypeWrongPinsAsync(_phone);
        Assert.Equal(15, await WaitAsync(phone: 1));
        _clock.Advance(TimeSpan.FromMinutes(15));

        // The owner does nothing meanwhile that would give any tries back.
        foreach (var minutes in (int[])[30, 60, 120, 240, 480, 960, 1440, 1440])
        {
            var thief = await ProveOnNewPhoneAsync();
            Assert.Equal((minutes, "wrong-pin"), (minutes, (await thief.SignInAsync(Wrong)).Problem));
            var next = await thief.SignInAsync(); // not even the right one
            Assert.Equal(("too-many-pins", $"{minutes * 60}"), (next.Problem, next.RetryAfter));
            Assert.Equal((minutes, null), (minutes, await WaitAsync(phone: 1)));
            _clock.Advance(TimeSpan.FromMinutes(minutes));
        }

        // Nor does the owner pay for all of that with a typo of their own: it is the first one on this phone.
        Assert.Equal("wrong-pin", (await owner.UnlockAsync(Wrong)).Problem);
        Assert.Equal(30, await WaitAsync(phone: 1));
        _clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.UnlockAsync()).Status);
        await ChangePinAsync(owner);
        Assert.Equal(Approved, await PayAsync(NewPin, phone: 1));
        await SignInOnNewPhoneAsync(NewPin);
    }

    /// <summary>The owner's phone still works while a thief keeps signing in busy. A new PIN lets the owner in there too.</summary>
    [Fact]
    public async Task A_new_PIN_ends_the_wait_for_signing_in()
    {
        var thief = await ProveOnNewPhoneAsync();
        for (var i = 0; i < 5; i++)
        {
            await thief.SignInAsync(Wrong);
        }

        _clock.Advance(TimeSpan.FromMinutes(15));
        thief = await ProveOnNewPhoneAsync();
        await thief.SignInAsync(Wrong);
        Assert.Equal("too-many-pins", (await thief.SignInAsync()).Problem);
        await _phone.UnlockAsync();
        await ChangePinAsync(_phone);

        await SignInOnNewPhoneAsync(NewPin);
    }

    /// <summary>
    /// The thief has the same session as the owner. So the owner has to leave it, and then the copy is worth nothing. Until then,
    /// the owner's own right PIN gives the thief no new tries.
    /// </summary>
    [Fact]
    public async Task Somebody_with_a_copied_cookie_locks_payments_once_and_never_again()
    {
        var thief = _phone.Copy();
        await TypeWrongPinsAsync(thief);
        _clock.Advance(TimeSpan.FromMinutes(15));
        foreach (var minutes in (int[])[30, 60, 120])
        {
            Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
            Assert.Equal("wrong-pin", (await thief.UnlockAsync(Wrong)).Problem);
            var next = await thief.UnlockAsync(Wrong);
            Assert.Equal(("too-many-pins", $"{minutes * 60}"), (next.Problem, next.RetryAfter));
            _clock.Advance(TimeSpan.FromMinutes(minutes));
        }

        // The owner signs in once more, on the same phone or another one, and gets a new PIN there.
        var again = await SignInOnNewPhoneAsync();
        await ChangePinAsync(again);
        for (var i = 0; i < 8; i++)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            await thief.UnlockAsync(Wrong);
        }

        Assert.Equal(("", Approved), (await WhyNotAsync(phone: 1), await PayAsync(NewPin, phone: 1)));
        Assert.Equal(("sign-in-again", "sign-in-again"), (await WhyNotAsync(), await PayAsync(NewPin)));
        await _phone.SignOutAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.UnlockAsync(Wrong)).Status);
    }

    /// <summary>
    /// Somebody with a copy of the cookie types four on the phone, where the owner's right PIN gives them back. The fifth comes from
    /// somewhere else. That works once with each, because the phone with the four has to pay for it.
    /// </summary>
    /// <param name="hasSignedIn">Whether a thief has locked payments by signing in before, and the owner has got a new PIN since.</param>
    [Theory]
    [InlineData("the thief signs in", false)]
    [InlineData("the owner mistypes once on another phone", false)]
    [InlineData("the owner mistypes once on another phone", true)]
    [InlineData("the thief has another phone", false)]
    public async Task Nobody_locks_payments_again_by_spreading_wrong_PINs(string fifth, bool hasSignedIn)
    {
        var copied = _phone.Copy();
        var other = await SignInOnNewPhoneAsync();
        var fresh = await SignInOnNewPhoneAsync(); // where the owner gets a new PIN
        var pin = Browser.Pin;
        if (hasSignedIn)
        {
            var thief = await ProveOnNewPhoneAsync();
            for (var i = 0; i < 5; i++)
            {
                Assert.Equal("wrong-pin", (await thief.SignInAsync(Wrong)).Problem);
            }

            _clock.Advance(TimeSpan.FromMinutes(15));
            await fresh.UnlockAsync();
            await ChangePinAsync(fresh, to: "581936");
            pin = "581936";
        }

        for (var round = 1; round <= 4; round++)
        {
            for (var i = 0; i < 4; i++)
            {
                await copied.UnlockAsync(Wrong); // later, most of these have to wait
            }

            Assert.Equal("wrong-pin", (fifth == "the thief signs in" ? await (await ProveOnNewPhoneAsync()).SignInAsync(Wrong) : await other.UnlockAsync(Wrong)).Problem);

            Assert.Equal((round, round == 1 ? "payments-locked" : ""), (round, await WhyNotAsync(phone: 2)));
            _clock.Advance(TimeSpan.FromHours(6)); // whatever has to wait has waited
            Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(pin)).Status);
            await fresh.UnlockAsync(pin);
            if (fifth == "the owner mistypes once on another phone")
            {
                Assert.Equal(HttpStatusCode.NoContent, (await other.UnlockAsync(pin)).Status);
            }

            if (round == 1)
            {
                await ChangePinAsync(fresh, from: pin);
                pin = NewPin;
            }

            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        // The phone with the one typo has paid nothing, and the one whose cookie was copied has to sign in again.
        Assert.Equal(Approved, await PayAsync(NewPin, phone: 1));
        Assert.Equal(Approved, await PayAsync(NewPin, phone: 2));
        Assert.Equal("sign-in-again", await PayAsync(NewPin));
    }

    /// <summary>
    /// Whoever has a copy of the cookie never types five in a row, and waits each time until the owner's right PIN gives them
    /// back. That ends with the twentieth in two weeks. Then a new count begins, because honest people mistype too.
    /// </summary>
    [Fact]
    public async Task Twenty_wrong_PINs_in_two_weeks_use_up_a_phone()
    {
        var other = await SignInOnNewPhoneAsync();
        for (var i = 0; i < 8; i++)
        {
            _clock.Advance(TimeSpan.FromDays(i == 0 ? 0 : 4)); // so the first four are over when the fifth four come
            await TypeWrongPinsAsync(_phone.Copy(), 4);
            _clock.Advance(TimeSpan.FromMinutes(1)); // ten PINs a minute
            Assert.Equal((i, HttpStatusCode.NoContent), (i, (await _phone.UnlockAsync()).Status));
            Assert.Equal((i, Approved), (i, await PayAsync()));
            await other.UnlockAsync(); // a phone that nobody uses for a month is signed out
        }

        foreach (var left in (int[])[3, 2, 1, 0])
        {
            Assert.Equal("", await WhyNotAsync());
            var wrong = await _phone.UnlockAsync(Wrong);
            Assert.Equal(("wrong-pin", left), (wrong.Problem, wrong.Body.GetProperty("triesLeft").GetInt32()));
        }

        var right = await _phone.UnlockAsync();
        Assert.Equal(("too-many-pins", "900"), (right.Problem, right.RetryAfter));
        Assert.Equal("", await WhyNotAsync(phone: 1)); // only this phone

        // They are over for good, also when the two weeks are.
        foreach (var wait in (TimeSpan[])[TimeSpan.FromMinutes(15), TimeSpan.FromDays(14)])
        {
            _clock.Advance(wait);
            Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
            Assert.Equal("sign-in-again", await PayAsync());
        }

        Assert.Equal(HttpStatusCode.NoContent, (await other.UnlockAsync()).Status);
        Assert.Equal(Approved, await PayAsync(phone: 1));
    }

    /// <summary>
    /// The thief's fourth in a row is also the twentieth in two weeks, so that phone has used up its tries already. Then the owner
    /// mistypes once on another phone. That is the fifth in a row, and it is the owner's phone that pays for it. ADR 0003 accepts
    /// that, because it happens once: from then on, what is typed on the first phone counts nowhere else.
    /// </summary>
    [Fact]
    public async Task If_the_fourth_in_a_row_is_also_the_twentieth_the_owners_typo_locks_payments_once()
    {
        var copied = _phone.Copy();
        var owner = await SignInOnNewPhoneAsync();
        var fresh = await SignInOnNewPhoneAsync(); // where the owner gets a new PIN
        for (var i = 0; i < 4; i++)
        {
            await TypeWrongPinsAsync(copied, 4);
            _clock.Advance(TimeSpan.FromMinutes(1)); // ten PINs a minute
            Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
        }

        await TypeWrongPinsAsync(copied, 4);
        Assert.Equal("", await WhyNotAsync(phone: 1));
        Assert.Equal("wrong-pin", (await owner.UnlockAsync(Wrong)).Problem);
        Assert.Equal("payments-locked", await WhyNotAsync(phone: 1));

        _clock.Advance(TimeSpan.FromMinutes(15));
        await fresh.UnlockAsync();
        await ChangePinAsync(fresh);
        Assert.Equal(("sign-in-again", ""), (await WhyNotAsync(phone: 1), await WhyNotAsync(phone: 2)));

        for (var i = 0; i < 4; i++)
        {
            await copied.UnlockAsync(Wrong); // most of these have to wait
        }

        Assert.Equal("wrong-pin", (await fresh.UnlockAsync(Wrong)).Problem);
        Assert.Equal(("", Approved), (await WhyNotAsync(phone: 2), await PayAsync(NewPin, phone: 2)));
    }

    /// <summary>
    /// Many guesses at the same moment have all been let in before the twentieth was counted. Whoever waits behind it gets no more
    /// tries, not even with the right PIN.
    /// </summary>
    [Fact(Timeout = 60_000)]
    public async Task Whoever_waits_behind_the_twentieth_wrong_PIN_gets_no_more_tries()
    {
        for (var i = 0; i < 4; i++)
        {
            await TypeWrongPinsAsync(_phone, 4);
            Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        await TypeWrongPinsAsync(_phone, 3);

        // As long as this is open, nobody is counted.
        await using var connection = new NpgsqlConnection(server.OwnerOfEverything);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using (var hold = new NpgsqlCommand($"select 1 from accounts.customers where id = '{_customer}' for update", connection))
        {
            await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var twentieth = _phone.Copy().UnlockAsync(Wrong);
        await UntilWaitingAsync(1);
        var payment = PayAsync();
        await UntilWaitingAsync(2);
        await transaction.RollbackAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("wrong-pin", "too-many-pins"), ((await twentieth).Problem, await payment));

        // They stand in a line: the first waits for this connection, and the next one for the first.
        async Task UntilWaitingAsync(int count)
        {
            while (await server.AskAsync(
                $"""
                with recursive line(pid) as (
                  select {connection.ProcessID} union select one.pid from pg_stat_activity one join line on line.pid = any(pg_blocking_pids(one.pid)))
                select count(*) - 1 from line
                """) != $"{count}")
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>
    /// A thief who types only four, and lets the owner's own mistake be the fifth, could do it again after each new PIN. But
    /// what was typed on a phone stays with that phone, until the right PIN is typed there.
    /// </summary>
    [Fact]
    public async Task What_a_stolen_phone_has_used_up_does_not_come_back_with_a_new_PIN()
    {
        var stolen = _phone;
        var owner = await SignInOnNewPhoneAsync();
        await TypeWrongPinsAsync(stolen, 4);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.UnlockAsync()).Status);
        await ChangePinAsync(owner);

        Assert.Equal("wrong-pin", (await stolen.UnlockAsync(Wrong)).Problem); // the fifth on this phone
        Assert.Equal("too-many-pins", (await stolen.UnlockAsync(Wrong)).Problem);

        Assert.Equal(("", Approved), (await WhyNotAsync(phone: 1), await PayAsync(NewPin, phone: 1)));
    }

    /// <summary>
    /// The owner found the phone again. The app opens with the PIN, and for everything else they sign in once more. A PIN that
    /// was guessed there would lead to a payment by any of the others: a new passkey pays, and so does a new PIN.
    /// </summary>
    [Fact]
    public async Task On_a_phone_with_five_wrong_PINs_the_right_one_opens_the_app_and_approves_nothing()
    {
        var other = await SignInOnNewPhoneAsync();
        await TypeWrongPinsAsync(_phone);
        _clock.Advance(TimeSpan.FromMinutes(15));
        await other.UnlockAsync();
        await ChangePinAsync(other); // payments are open again

        // Each thing that somebody can approve, also what another ticket adds later. Only unlocking is named here.
        var subjects = SubjectsOfApprovals();
        Assert.True(subjects.Count >= 6);
        foreach (var subject in subjects)
        {
            Assert.Equal((subject, subject == ApprovalSubject.Unlock ? Approved : "sign-in-again"), (subject, await ApproveAsync(subject, NewPin)));
            Assert.Equal((subject, Approved), (subject, await ApproveAsync(subject, NewPin, phone: 1)));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal("sign-in-again", await PayAsync(Wrong)); // and it says nothing about the PIN
        Assert.Equal("sign-in-again", await WhyNotAsync());

        // The same through the door that the app uses.
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(NewPin)).Status);
        foreach (var what in Enum.GetValues<ApprovalInAdvance>())
        {
            var refused = await _phone.ApproveAsync(JsonNamingPolicy.CamelCase.ConvertName($"{what}"), NewPin);
            Assert.Equal((what, HttpStatusCode.Forbidden, "sign-in-again"), (what, refused.Status, refused.Problem));
        }
    }

    /// <summary>A number has ten PINs a minute. Whoever floods a phone that has to wait takes none of them from its owner.</summary>
    [Fact(Timeout = 60_000)]
    public async Task A_phone_that_has_to_wait_uses_up_no_turns()
    {
        var owner = await SignInOnNewPhoneAsync();
        await TypeWrongPinsAsync(_phone);
        _clock.Advance(TimeSpan.FromMinutes(15));
        await _phone.UnlockAsync(Wrong);
        _clock.Advance(TimeSpan.FromMinutes(1));

        // As long as this is open, whoever wants to check a PIN has to wait with the turn in their hand.
        await using var connection = new NpgsqlConnection(server.OwnerOfEverything);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using (var hold = new NpgsqlCommand($"select 1 from accounts.customers where id = '{_customer}' for update", connection))
        {
            await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var flood = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _phone.Copy().UnlockAsync(Wrong))).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.All(flood, answer => Assert.Equal(("too-many-pins", $"{29 * 60}"), (answer.Problem, answer.RetryAfter)));
        var right = owner.UnlockAsync();
        await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, (await right).Status);
    }

    /// <summary>What the endpoint of a payment does with the PIN.</summary>
    /// <returns>"approved", or the problem.</returns>
    private Task<string> PayAsync(string pin = Browser.Pin, int phone = 0) => ApproveAsync(ApprovalSubject.Payment(Guid.CreateVersion7(), Terms), pin, phone);

    private static readonly PaymentTerms Terms = new(Guid.NewGuid(), new("jasmine", "1"), new("cloud", "2"), Amount: 100, Fee: 0, Until: DateTimeOffset.UnixEpoch);

    private async Task<string> ApproveAsync(ApprovalSubject subject, string pin, int phone = 0)
    {
        var result = "";
        await _copy.AsPhoneAsync(
            _customer,
            async (services, context) =>
            {
                var check = await services.GetRequiredService<IApprovals>().CheckAsync(new Proof(pin), subject, context, TestContext.Current.CancellationToken);
                result = check.IsApproved(out _, out var refusal) ? Approved : ProblemOf(refusal);
            },
            phone);
        return result;
    }

    /// <summary>What somebody hears when they prepare a payment.</summary>
    private async Task<string> WhyNotAsync(int phone = 0)
    {
        var result = "";
        await _copy.AsPhoneAsync(
            _customer,
            async (services, _) => result = ProblemOf(await services.GetRequiredService<IApprovals>().WhyNoPaymentAsync(TestContext.Current.CancellationToken)),
            phone);
        return result;
    }

    /// <summary>How many minutes a phone has to wait before it can try a PIN, or null. Asking changes nothing.</summary>
    private async Task<double?> WaitAsync(int phone)
    {
        TimeSpan? wait = null;
        await _copy.AsPhoneAsync(
            _customer,
            async (services, _) => wait = await services.GetRequiredService<CustomerDirectory>()
                .FindWaitAsync(_customer, services.GetRequiredService<CurrentSession>().Id, TestContext.Current.CancellationToken),
            phone);
        return wait is { } time ? Math.Round(time.TotalMinutes, 3) : null; // PostgreSQL keeps millionths of a second
    }

    /// <summary>Everything in <see cref="ApprovalSubject"/> that makes one: a property, or a method that takes ids, a hash or what is paid.</summary>
    private static List<ApprovalSubject> SubjectsOfApprovals()
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        return
        [
            .. typeof(ApprovalSubject).GetProperties(all).Where(one => one.PropertyType == typeof(ApprovalSubject)).Select(one => (ApprovalSubject)one.GetValue(null)!),
            .. from method in typeof(ApprovalSubject).GetMethods(all)
               where method.ReturnType == typeof(ApprovalSubject) && !method.IsSpecialName
               select (ApprovalSubject)method.Invoke(null, [.. method.GetParameters().Select(one =>
                   one.ParameterType == typeof(string) ? "0A1B" : one.ParameterType == typeof(PaymentTerms) ? Terms : (object)Guid.CreateVersion7())])!,
        ];
    }

    private static string ProblemOf(IResult? refusal) =>
        (refusal as IValueHttpResult<Microsoft.AspNetCore.Mvc.ProblemDetails>)?.Value?.Type?.Replace("/problems/", "", StringComparison.Ordinal) ?? "";

    private static async Task TypeWrongPinsAsync(Browser phone, int count = 5)
    {
        for (var i = 0; i < count; i++)
        {
            Assert.Equal("wrong-pin", (await phone.UnlockAsync(Wrong)).Problem);
        }
    }

    private async Task<Browser> SignInOnNewPhoneAsync(string pin = Browser.Pin)
    {
        _clock.Advance(TimeSpan.FromSeconds(1)); // so it is the second one
        var phone = await ProveOnNewPhoneAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SignInAsync(pin)).Status);
        return phone;
    }

    /// <summary>Somebody types the number and the code that came to it.</summary>
    private async Task<Browser> ProveOnNewPhoneAsync()
    {
        var phone = new Browser(_copy.Http);
        await phone.ProveAsync(_number);
        return phone;
    }

    private async Task ChangePinAsync(Browser phone, string from = Browser.Pin, string to = NewPin)
    {
        _clock.Advance(TimeSpan.FromMinutes(1)); // ten PINs a minute
        Assert.Equal(HttpStatusCode.OK, (await phone.ApproveAsync("changePin", from)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Put, "/me/pin", new { pin = to })).Status);
        _clock.Advance(TimeSpan.FromMinutes(1));
    }
}
