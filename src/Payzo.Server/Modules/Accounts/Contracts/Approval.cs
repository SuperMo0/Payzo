using System.Diagnostics.CodeAnalysis;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// Exactly one thing that somebody can approve. It goes into the challenge that a phone signs and into what is kept of an
/// approval, so an approval for one thing is worth nothing for another. Of what there can be many, such as payments, the
/// id says which one. Nobody can leave it out, because there is no other way to make one of these.
/// </summary>
public sealed record ApprovalSubject
{
    private readonly string _name;

    private ApprovalSubject(string name) => _name = name;

    /// <summary>Choosing another PIN.</summary>
    public static ApprovalSubject ChangePin { get; } = new("change-pin");

    /// <summary>Turning Face ID on for this phone.</summary>
    public static ApprovalSubject AddPasskey { get; } = new("add-passkey");

    /// <summary>Turning Face ID off for this phone.</summary>
    public static ApprovalSubject RemovePasskey { get; } = new("remove-passkey");

    /// <summary>Opening this phone again after it was locked.</summary>
    public static ApprovalSubject Unlock { get; } = new("unlock") { PinAlwaysCounts = true };

    /// <summary>Linking a bank account. Which one, the person then says on the bank's own page.</summary>
    public static ApprovalSubject LinkAccount { get; } = new("link-account");

    /// <summary>Taking a linked bank account away.</summary>
    /// <param name="account">The id of the linked account.</param>
    /// <param name="receiveAt">Where money arrives instead, if the person had to choose that.</param>
    public static ApprovalSubject RemoveAccount(Guid account, Guid? receiveAt) =>
        new(receiveAt is null ? $"remove-account/{account}" : $"remove-account/{account}/receive-at/{receiveAt}");

    /// <summary>Letting money arrive in another linked bank account.</summary>
    /// <param name="account">The id of the linked account.</param>
    public static ApprovalSubject ReceiveAt(Guid account) => new($"receive-at/{account}");

    /// <summary>Sending the receipts of this person to an email address.</summary>
    /// <param name="addressHash">Stands for the address, which nobody may read here: this gets into the log.</param>
    public static ApprovalSubject ReceiptsTo(string addressHash) => new($"receipts-to/{addressHash}");

    /// <summary>One payment, as its intent says it. It is another subject as soon as anything about the payment is different.</summary>
    /// <param name="intent">The id of the payment intent.</param>
    /// <param name="terms">What the person approves, from the intent that the server has saved and never from a request.</param>
    internal static ApprovalSubject Payment(Guid intent, PaymentTerms terms) => new($"payment/{intent}") { Terms = terms };

    /// <summary>Whether money moves. Five wrong PINs lock that, wherever they were typed.</summary>
    [MemberNotNullWhen(true, nameof(Terms))]
    public bool IsPayment => Terms is not null;

    /// <summary>What the phone signs, if this is a payment. It never gets into a log: that has only the id.</summary>
    internal PaymentTerms? Terms { get; private init; }

    /// <summary>
    /// Whether the PIN approves this also on a phone that has used up its tries. If nobody says so, it doesn't: somebody
    /// may be guessing there. The only one is unlocking, because it shows no more than the phone has shown before, and
    /// whoever mistyped five times can go on looking. Everything else leads to money in the end: a new passkey pays, and so
    /// does a new PIN.
    /// </summary>
    public bool PinAlwaysCounts { get; private init; }

    public override string ToString() => _name;
}

/// <summary>
/// The proof that the person approved exactly one thing, a moment ago. The method that does the thing takes it as an
/// argument and starts with <see cref="MustBeFor"/>. So nobody can forget to ask for it: without one, the code doesn't
/// build.
/// </summary>
public sealed class Approval
{
    private readonly ApprovalSubject _subject;

    /// <summary>Only what has checked a proof makes one. <c>ApprovalTests</c> looks through the whole server for others.</summary>
    internal Approval(ApprovalSubject subject, string securityStamp, ApprovedWith? with = null, PasskeyProof? passkey = null) =>
        (_subject, SecurityStamp, With, Passkey) = (subject, securityStamp, with, passkey);

    /// <summary>What the person showed. The bank and the audit log hear it. Null if they showed it with an earlier request, which no payment does.</summary>
    public ApprovedWith? With { get; }

    /// <summary>What shows it to somebody else, if a payment was approved with a passkey.</summary>
    internal PasskeyProof? Passkey { get; }

    /// <summary>Identity changes this with every new PIN, so it says with which PIN the approval was given.</summary>
    internal string SecurityStamp { get; }

    /// <exception cref="InvalidOperationException">It is an approval for something else. That is a mistake in the code.</exception>
    public void MustBeFor(ApprovalSubject subject)
    {
        if (_subject != subject)
        {
            throw new InvalidOperationException($"This approval is for {_subject}, not for {subject}.");
        }
    }
}

/// <param name="Id">Our own id of the passkey, for the audit log. It says nothing about the phone.</param>
/// <param name="Signed">For the bank.</param>
internal sealed record PasskeyProof(Guid Id, SignedApproval Signed);

/// <summary>What shows that it was the person.</summary>
public enum ApprovedWith
{
    Pin,

    /// <summary>Their phone signed it, after Face ID or a fingerprint.</summary>
    Passkey,
}

/// <summary>What came of checking a proof: an approval, or what to answer instead.</summary>
public sealed class ApprovalCheck
{
    private readonly Approval? _approval;
    private readonly IResult? _refusal;

    internal ApprovalCheck(Approval approval) => _approval = approval;

    internal ApprovalCheck(IResult refusal) => _refusal = refusal;

    /// <param name="approval">What the method that does the thing asks for.</param>
    /// <param name="refusal">What to answer if the proof wasn't good.</param>
    public bool IsApproved([NotNullWhen(true)] out Approval? approval, [NotNullWhen(false)] out IResult? refusal)
    {
        (approval, refusal) = (_approval, _refusal);
        return approval is not null;
    }
}
