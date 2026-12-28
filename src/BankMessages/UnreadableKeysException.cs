namespace BankMessages;

/// <summary>The other side doesn't say with which keys to check its signatures, and what we know is too old. Or nobody may ask it now.</summary>
public sealed class UnreadableKeysException(Uri address, TimeSpan askAgainAfter, Exception? cause = null) : Exception($"There is no usable key set at {address}, or it took too long.", cause)
{
    /// <summary>Before this, no message makes anybody ask there.</summary>
    public TimeSpan AskAgainAfter => askAgainAfter;
}
