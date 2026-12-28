using Microsoft.Extensions.Options;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <summary>For whom a place at a bank is, in the order in which they get one.</summary>
internal enum PlaceFor
{
    /// <summary>
    /// A payment that can still be sent, and whose bank has never shown that it has it. Only such a one can come too late. One that is too old to be
    /// sent isn't new any more, also if it never went out. In an outage, all of those would otherwise keep the last places for good.
    /// </summary>
    New,

    /// <summary>Any other without an ending.</summary>
    Open,

    /// <summary>
    /// One that has ended, and of which a bank has said something since. A bank can say that about any number of old payments at once, and somebody
    /// else is paying now.
    /// </summary>
    Ended,
}

/// <summary>
/// How many payments this copy of the server has waiting at each bank. A silent bank keeps everybody waiting who asks it, so
/// they have to stand at that bank and nowhere else: neither at another payer's bank, nor in a line for all banks together.
/// There is no limit for all of them, because somebody who only waits costs next to nothing.
/// </summary>
internal sealed class BankPlaces(IOptions<PaymentsSettings> settings, PaymentSignal signal)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, int> _taken = [];

    /// <summary>The last places are for new payments. Those that have ended find one only while at least half of the others are free.</summary>
    private int MostFor(PlaceFor whom)
    {
        var others = settings.Value.AtOnceAtOneBank - settings.Value.KeptForNewPayments;
        return whom switch { PlaceFor.New => settings.Value.AtOnceAtOneBank, PlaceFor.Open => others, _ => Math.Max(1, others / 2) };
    }

    /// <returns>Null if there is none left.</returns>
    public Place? TryTake(string bank, PlaceFor whom)
    {
        lock (_lock)
        {
            var taken = _taken.GetValueOrDefault(bank);
            if (taken >= MostFor(whom))
            {
                return null;
            }

            _taken[bank] = taken + 1;
            return new(this, bank, whom);
        }
    }

    /// <summary>The banks where such a payment finds no place now.</summary>
    public string[] FullFor(PlaceFor whom)
    {
        lock (_lock)
        {
            return [.. _taken.Where(bank => bank.Value >= MostFor(whom)).Select(bank => bank.Key)];
        }
    }

    private void GiveBack(string bank)
    {
        bool hadTooMany;
        lock (_lock)
        {
            hadTooMany = _taken[bank]-- >= MostFor(PlaceFor.Open);
        }

        if (hadTooMany)
        {
            signal.Wake(); // others may be waiting for it
        }
    }

    /// <summary>One place at one bank at a time. Give it back when nobody waits for that bank any more.</summary>
    internal sealed class Place(BankPlaces places, string bank, PlaceFor whom) : IDisposable
    {
        private string? _bank = bank;

        /// <summary>Leaves this bank and goes to another one.</summary>
        /// <returns>False if there is no place there. Then this one stays as it is.</returns>
        public bool TryMoveTo(string other)
        {
            if (other == _bank)
            {
                return true;
            }

            if (places.TryTake(other, whom == PlaceFor.Ended ? whom : PlaceFor.Open) is null)
            {
                return false;
            }

            places.GiveBack(_bank!);
            _bank = other;
            return true;
        }

        public void Dispose()
        {
            if (_bank is { } last)
            {
                _bank = null;
                places.GiveBack(last);
            }
        }
    }
}
