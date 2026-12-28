using Microsoft.Extensions.Options;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <summary>
/// How many payments this copy of the server has waiting at each bank. A silent bank keeps everybody waiting who asks it, so
/// they have to stand at that bank and nowhere else: neither at another payer's bank, nor in a line for all banks together.
/// There is no limit for all of them, because somebody who only waits costs next to nothing.
/// </summary>
internal sealed class BankPlaces(IOptions<PaymentsSettings> settings, PaymentSignal signal)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, int> _taken = [];

    private int Most => settings.Value.AtOnceAtOneBank;

    /// <summary>
    /// The last places are for new payments: those that can still be sent, and whose bank has never shown that it has them. Only
    /// they can come too late. One that is too old to be sent isn't new any more, also if it never went out. In an outage, all of
    /// those would otherwise keep these places for good.
    /// </summary>
    private int MostForOthers => Most - settings.Value.KeptForNewPayments;

    /// <summary>
    /// A payment that has ended, and of which a bank has said something since, finds a place only while at least half of those are free. A bank can
    /// say that about any number of old payments at once, and somebody else is paying now.
    /// </summary>
    private int MostForEnded => Math.Max(1, MostForOthers / 2);

    /// <param name="isNew">Whether it is such a payment.</param>
    /// <param name="hasEnded">Whether it has an ending already.</param>
    /// <returns>Null if there is none left.</returns>
    public Place? TryTake(string bank, bool isNew, bool hasEnded = false)
    {
        lock (_lock)
        {
            var taken = _taken.GetValueOrDefault(bank);
            if (taken >= (isNew ? Most : hasEnded ? MostForEnded : MostForOthers))
            {
                return null;
            }

            _taken[bank] = taken + 1;
            return new(this, bank, hasEnded);
        }
    }

    /// <summary>The banks where nobody finds a place now, those where only a new payment does, and those where only one without an ending does.</summary>
    public (string[] Full, string[] OnlyForNew, string[] NotForEnded) Look()
    {
        lock (_lock)
        {
            return (With(Most), With(MostForOthers), With(MostForEnded));
        }

        string[] With(int taken) => [.. _taken.Where(bank => bank.Value >= taken).Select(bank => bank.Key)];
    }

    private void GiveBack(string bank)
    {
        bool hadTooMany;
        lock (_lock)
        {
            hadTooMany = _taken[bank]-- >= MostForOthers;
        }

        if (hadTooMany)
        {
            signal.Wake(); // others may be waiting for it
        }
    }

    /// <summary>One place at one bank at a time. Give it back when nobody waits for that bank any more.</summary>
    internal sealed class Place(BankPlaces places, string bank, bool hasEnded) : IDisposable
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

            if (places.TryTake(other, isNew: false, hasEnded) is null)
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
