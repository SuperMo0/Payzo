using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Carrying;

namespace Payzo.Server.Tests.Payments;

/// <summary>How many payments wait at a bank. <see cref="CarryingTests"/> shows what that is good for.</summary>
public sealed class BankPlacesTests
{
    private readonly BankPlaces _places = new(Options.Create(new PaymentsSettings { AtOnceAtOneBank = 3, KeptForNewPayments = 1 }), new PaymentSignal());

    /// <summary>However many banks are silent, there is room at the next one.</summary>
    [Fact]
    public void What_waits_at_one_bank_takes_no_place_at_another()
    {
        foreach (var bank in Enumerable.Range(1, 100).Select(number => $"bank-{number}"))
        {
            Assert.Equal((bank, true, true, true, false), (bank, IsFree(bank, isNew: true), IsFree(bank, isNew: true), IsFree(bank, isNew: true), IsFree(bank, isNew: true)));
        }
    }

    [Fact]
    public void The_last_places_are_for_payments_that_were_never_sent()
    {
        Assert.Equal((true, true, false), (IsFree("jasmine"), IsFree("jasmine"), IsFree("jasmine")));
        Assert.Equal(("", "jasmine"), Look());

        Assert.True(IsFree("jasmine", isNew: true));
        Assert.Equal(("jasmine", "jasmine"), Look());
    }

    [Fact]
    public void Whoever_goes_on_to_the_other_bank_leaves_a_place_behind()
    {
        var (first, second) = (_places.TryTake("jasmine", isNew: true)!, _places.TryTake("jasmine", isNew: true)!);
        Assert.True(first.TryMoveTo("jasmine")); // it is there already
        Assert.True(IsFree("cloud"));

        Assert.True(first.TryMoveTo("cloud"));
        Assert.Equal(("", "cloud"), Look());
        Assert.False(second.TryMoveTo("cloud")); // the last one there is for a new payment
        Assert.True(IsFree("jasmine")); // so the second is still here, and only the first has left

        first.Dispose();
        first.Dispose(); // a place is given back once
        second.Dispose();
        Assert.Equal((true, false), (IsFree("cloud"), IsFree("cloud")));
    }

    private bool IsFree(string bank, bool isNew = false) => _places.TryTake(bank, isNew) is not null;

    private (string Full, string OnlyForNew) Look()
    {
        var (full, onlyForNew) = _places.Look();
        return (string.Join(' ', full), string.Join(' ', onlyForNew));
    }
}
