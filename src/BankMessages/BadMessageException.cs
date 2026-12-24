namespace BankMessages;

/// <summary>A message that isn't what it should be. It never says what was in it, so it can go into a log.</summary>
public class BadMessageException(string reason) : Exception(reason);

/// <summary>
/// A message that doesn't count, although its signature, its kind, its sender and its receiver are all right. So it is the sender's word, and
/// whoever keeps messages as proof keeps this one too.
/// </summary>
/// <param name="opened">What came. Nothing may follow from it but what <paramref name="why"/> leaves.</param>
public sealed class UncountedMessageException(WhyUncounted why, OpenedMessage opened)
    : BadMessageException(why == WhyUncounted.WrongTime ? "It is too old, or from the future." : "It answers another question.")
{
    public WhyUncounted Why => why;

    public OpenedMessage Opened => opened;
}

public enum WhyUncounted
{
    /// <summary>Its time is over or hasn't come yet, or it says that it counts for longer than a message may. If it is an answer, it is one to our question.</summary>
    WrongTime,

    /// <summary>It names another question than ours, or none. Its time may be wrong too.</summary>
    AnotherQuestion,
}
