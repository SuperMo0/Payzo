using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Five wrong PINs lock payments until there is a new one. And nobody can turn that against the owner for ever: neither with
/// a stolen phone, nor with a copy of its cookie. No endpoint pays yet, so these tests ask the part that will.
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

        // Wherever they were typed, they count together. A payment is one of these places.
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        await other.SignInAsync(Wrong);
        await other.SignInAsync(Wrong);
        await _phone.UnlockAsync(Wrong);
        await _phone.ApproveAsync("changePin", Wrong);
        Assert.Equal("", await WhyNotAsync());
        Assert.Equal("wrong-pin", await PayAsync(Wrong));

        // Not only for the time of the pause, and not even for the right PIN.
        Assert.Equal(("payments-locked", "payments-locked"), (await WhyNotAsync(), await PayAsync()));
        _clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
        Assert.Equal(("payments-locked", "payments-locked"), (await WhyNotAsync(), await PayAsync()));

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

        // From now on, the thief makes only the stolen phone wait, longer each time.
        foreach (var minutes in (int[])[30, 60, 120, 240, 480, 960, 1440, 1440])
        {
            Assert.Equal("wrong-pin", (await stolen.UnlockAsync(Wrong)).Problem);
            var next = await stolen.UnlockAsync(Wrong);
            Assert.Equal(("too-many-pins", $"{minutes * 60}"), (next.Problem, next.RetryAfter));

            Assert.Equal(("", Approved), (await WhyNotAsync(phone: 1), await PayAsync(NewPin, phone: 1)));
            Assert.Equal(HttpStatusCode.NoContent, (await owner.UnlockAsync(NewPin)).Status);
            _clock.Advance(TimeSpan.FromMinutes(minutes));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await new Func<Task<Answer>>(async () =>
        {
            var third = new Browser(_copy.Http);
            await third.ProveAsync(_number);
            return await third.SignInAsync(NewPin);
        })()).Status);
    }

    /// <summary>The thief has the same session as the owner. So the owner has to leave it, and then the copy is worth nothing.</summary>
    [Fact]
    public async Task Somebody_with_a_copied_cookie_locks_payments_once_and_never_again()
    {
        var thief = _phone.Copy();
        await TypeWrongPinsAsync(thief);
        _clock.Advance(TimeSpan.FromMinutes(15));
        await _phone.UnlockAsync();
        await ChangePinAsync(_phone);

        for (var i = 0; i < 8; i++)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            await thief.UnlockAsync(Wrong);
        }

        // Payments are open, only not with a PIN on the phone whose cookie was copied.
        Assert.Equal(("sign-in-again-to-pay", "sign-in-again-to-pay"), (await WhyNotAsync(), await PayAsync(NewPin)));
        await _phone.SignOutAsync();
        var again = await SignInOnNewPhoneAsync(NewPin);
        Assert.Equal(("", Approved), (await WhyNotAsync(), await PayAsync(NewPin)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.UnlockAsync(Wrong)).Status);
        Assert.True(await again.SeesPersonAsync());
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

    /// <summary>The owner found the phone again. The app opens with the PIN, and to pay they sign in once more.</summary>
    [Fact]
    public async Task On_a_phone_with_five_wrong_PINs_the_right_one_opens_the_app_and_pays_nothing()
    {
        await SignInOnNewPhoneAsync();
        await TypeWrongPinsAsync(_phone);
        _clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
        await ChangePinAsync(_phone);

        Assert.Equal(("sign-in-again-to-pay", "sign-in-again-to-pay"), (await WhyNotAsync(), await PayAsync(NewPin)));
        Assert.Equal("sign-in-again-to-pay", await PayAsync(Wrong)); // and it says nothing about the PIN
        Assert.Equal(Approved, await PayAsync(NewPin, phone: 1));
    }

    /// <summary>What the endpoint of a payment does with the PIN.</summary>
    /// <returns>"approved", or the problem.</returns>
    private async Task<string> PayAsync(string pin = Browser.Pin, int phone = 0)
    {
        var result = "";
        await _copy.AsPhoneAsync(
            _customer,
            async (services, context) =>
            {
                var intent = ApprovalSubject.Payment(Guid.CreateVersion7());
                var check = await services.GetRequiredService<IApprovals>().CheckAsync(new Proof(pin), intent, context, TestContext.Current.CancellationToken);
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
        var phone = new Browser(_copy.Http);
        await phone.ProveAsync(_number);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SignInAsync(pin)).Status);
        return phone;
    }

    private async Task ChangePinAsync(Browser phone)
    {
        _clock.Advance(TimeSpan.FromMinutes(1)); // ten PINs a minute
        Assert.Equal(HttpStatusCode.OK, (await phone.ApproveAsync("changePin")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Put, "/me/pin", new { pin = NewPin })).Status);
        _clock.Advance(TimeSpan.FromMinutes(1));
    }
}
