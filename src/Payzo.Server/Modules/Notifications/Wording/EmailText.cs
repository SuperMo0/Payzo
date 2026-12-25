namespace Payzo.Server.Modules.Notifications.Wording;

/// <summary>
/// What stands in an email, from top to bottom. The name of a person can be in <see cref="Paragraphs"/> and <see cref="Facts"/>, and
/// nothing else that is from somebody else. None of it is HTML. It is public only because the page is, as every <c>.razor</c> file.
/// </summary>
/// <param name="Subject">Others can read it on a locked screen. It has no name in it, and no code.</param>
/// <param name="Note">That the money isn't real, as long as it isn't.</param>
public sealed record EmailText(string Subject, string Title, string? Note)
{
    public IReadOnlyList<string> Paragraphs { get; init; } = [];

    /// <summary>Six digits, on a line of their own.</summary>
    public string? Code { get; init; }

    public IReadOnlyList<string> AfterCode { get; init; } = [];

    public IReadOnlyList<EmailFact> Facts { get; init; } = [];

    public EmailLink? Link { get; init; }

    /// <summary>Why this came, and what somebody can do about it.</summary>
    public IReadOnlyList<string> Footer { get; init; } = [];

    /// <summary>Never what is in it.</summary>
    public override string ToString() => "****";
}

/// <param name="Name">What it is, such as "When".</param>
/// <param name="Value">What it says, with the invisible signs that keep a name or a number in its place (<c>Words.Name</c>, <c>Words.LeftToRight</c>).</param>
public sealed record EmailFact(string Name, string Value)
{
    /// <summary>Never what it says: it can be somebody's name.</summary>
    public override string ToString() => Name;
}

/// <param name="Words">What stands on it.</param>
/// <param name="Address">Always a page of our own.</param>
public sealed record EmailLink(string Words, Uri Address);

/// <summary>What a receipt is about.</summary>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Person">The full name of the other one.</param>
/// <param name="Number">The payment's, as the banks know it.</param>
/// <param name="At">When it was approved, by the clocks in Damascus.</param>
/// <param name="BackAt">When it came back, by the same.</param>
/// <param name="Page">Where the app shows it.</param>
internal sealed record ReceiptFacts(long Amount, string Person, string Number, DateTime At, DateTime? BackAt, Uri Page)
{
    /// <summary>Never a name, so it can't end up in a log by accident.</summary>
    public override string ToString() => Number;
}
