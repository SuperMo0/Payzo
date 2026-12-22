namespace BankMessages;

/// <summary>A message that isn't what it should be. It never says what was in it, so it can go into a log.</summary>
public sealed class BadMessageException(string reason, Exception? cause = null) : Exception(reason, cause);
