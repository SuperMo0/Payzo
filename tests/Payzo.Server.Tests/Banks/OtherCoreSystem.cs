using BankGateway.CoreSystem;

namespace Payzo.Server.Tests.Banks;

/// <summary>A core system that is right except for what a test changes about it.</summary>
internal abstract class OtherCoreSystem(ICoreSystem right) : ICoreSystem
{
    public virtual Task<Person?> FindPersonAsync(string link, CancellationToken cancellationToken) => right.FindPersonAsync(link, cancellationToken);

    public virtual Task<Balance?> ReadBalanceAsync(string link, CancellationToken cancellationToken) => right.ReadBalanceAsync(link, cancellationToken);

    public virtual Task<NameAnswer> FindNameAsync(string partner, string accountNumber, CancellationToken cancellationToken) =>
        right.FindNameAsync(partner, accountNumber, cancellationToken);

    public virtual Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => right.BookAsync(order, cancellationToken);

    public virtual Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
        right.FindBookingAsync(partner, reference, cancellationToken);

    public virtual Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken) => right.ListDayAsync(day, cancellationToken);

    public virtual Task EndLinkAsync(string link, CancellationToken cancellationToken) => right.EndLinkAsync(link, cancellationToken);
}

/// <summary>A core system that never gets to the order, so the bank can say only that it has it.</summary>
internal sealed class Undecided(ICoreSystem right) : OtherCoreSystem(right)
{
    public override Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => Task.FromResult(new BookingAnswer(BookingOutcome.TooLate));
}
