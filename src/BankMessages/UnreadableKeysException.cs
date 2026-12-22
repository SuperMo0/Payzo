namespace BankMessages;

/// <summary>The other side doesn't say with which keys to check its signatures, and what we know is too old.</summary>
public sealed class UnreadableKeysException(Uri address, Exception cause) : Exception($"There is no key set at {address}, or it took too long.", cause);
