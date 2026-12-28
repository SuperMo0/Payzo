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
            Assert.Equal((bank, true, true, true, false), (bank, IsFree(bank, PlaceFor.New), IsFree(bank, PlaceFor.New), IsFree(bank, PlaceFor.New), IsFree(bank, PlaceFor.New)));
        }
    }

    [Fact]
    public void The_last_places_are_for_payments_that_were_never_sent()
    {
        Assert.Equal((true, true, false), (IsFree("jasmine"), IsFree("jasmine"), IsFree("jasmine")));
        Assert.Equal(("", "jasmine", "jasmine"), Full());

        Assert.True(IsFree("jasmine", PlaceFor.New));
        Assert.Equal(("jasmine", "jasmine", "jasmine"), Full());
    }

    [Fact]
    public void Whoever_goes_on_to_the_other_bank_leaves_a_place_behind()
    {
        var (first, second) = (_places.TryTake("jasmine", PlaceFor.New)!, _places.TryTake("jasmine", PlaceFor.New)!);
        Assert.True(first.TryMoveTo("jasmine")); // it is there already
        Assert.True(IsFree("cloud"));

        Assert.True(first.TryMoveTo("cloud"));
        Assert.Equal(("", "cloud", "jasmine cloud"), Full());
        Assert.False(second.TryMoveTo("cloud")); // the last one there is for a new payment
        Assert.True(IsFree("jasmine")); // so the second is still here, and only the first has left

        first.Dispose();
        first.Dispose(); // a place is given back once
        second.Dispose();
        Assert.Equal((true, false), (IsFree("cloud"), IsFree("cloud")));
    }

    /// <summary>
    /// A bank can say something about any number of payments that ended long ago. Each finds a place only while half of those for ordinary payments
    /// are free, also when it goes on to the recipient's bank.
    /// </summary>
    [Fact]
    public void Payments_that_have_ended_leave_room_for_those_that_have_not()
    {
        var places = new BankPlaces(Options.Create(new PaymentsSettings { AtOnceAtOneBank = 8, KeptForNewPayments = 2 }), new PaymentSignal());
        var ended = Enumerable.Range(0, 5).Select(_ => places.TryTake("jasmine", PlaceFor.Ended)).ToList();

        Assert.Equal([true, true, true, false, false], ended.Select(place => place is not null));
        Assert.Equal(["jasmine"], places.FullFor(PlaceFor.Ended));
        Assert.Empty(places.FullFor(PlaceFor.Open));
        Assert.Equal([true, true, true, false], Enumerable.Range(0, 4).Select(_ => places.TryTake("jasmine", PlaceFor.Open) is not null));

        for (var i = 0; i < 3; i++)
        {
            Assert.NotNull(places.TryTake("cloud", PlaceFor.Open));
        }

        Assert.False(ended[0]!.TryMoveTo("cloud"));
        Assert.True(places.TryTake("damascus", PlaceFor.Open)!.TryMoveTo("cloud"));
    }

    private bool IsFree(string bank, PlaceFor whom = PlaceFor.Open) => _places.TryTake(bank, whom) is not null;

    private (string New, string Open, string Ended) Full() => (FullFor(PlaceFor.New), FullFor(PlaceFor.Open), FullFor(PlaceFor.Ended));

    private string FullFor(PlaceFor whom) => string.Join(' ', _places.FullFor(whom));
}
