using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Accounts.Approvals;

/// <summary>
/// The few things that take more than one request, so that the person approves them first. Nothing else can be approved
/// in advance, and above all no payment: its proof comes with the request that pays (<see cref="IApprovals"/>).
/// </summary>
internal enum ApprovalInAdvance
{
    /// <summary>Choosing another PIN.</summary>
    ChangePin,

    /// <summary>Turning Face ID on for this phone.</summary>
    AddPasskey,

    /// <summary>Turning Face ID off for this phone.</summary>
    RemovePasskey,
}

/// <summary>
/// Keeps an approval for a later request. Only whoever gave it can use it: the app gets a random secret, which the next
/// request sends back in a header. The session wouldn't do, because a thief with a copy of the cookie is on the same one.
/// </summary>
internal sealed class ApprovalsInAdvance(OneTimeNotes notes)
{
    public const string Header = "Payzo-Approval";

    /// <summary>Call it only right after a proof was checked, or when somebody has just chosen their PIN.</summary>
    /// <param name="session">The phone it counts for.</param>
    /// <returns>What the app has to send back.</returns>
    public async Task<string> KeepAsync(ApprovalInAdvance what, Guid session)
    {
        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        await notes.KeepAsync(NameOf(secret), TextFor(what, session));
        return secret;
    }

    /// <summary>
    /// Whether there is an approval, without using it up. Ask this before anything that costs something or says something.
    /// </summary>
    public async Task<bool> HasAsync(string? secret, ApprovalInAdvance what, Guid session) =>
        secret is not null && (await notes.LookAsync(NameOf(secret)))?.Text == TextFor(what, session);

    /// <summary>Uses an approval up. Of two requests at the same moment, only one gets it.</summary>
    public async Task<Approval?> TakeAsync(string? secret, ApprovalInAdvance what, Guid session) =>
        secret is not null && await notes.TakeAsync(NameOf(secret)) is { } note && note.Text == TextFor(what, session)
            ? new(SubjectOf(what), note.SecurityStamp)
            : null;

    public static ApprovalSubject SubjectOf(ApprovalInAdvance what) => what switch
    {
        ApprovalInAdvance.ChangePin => ApprovalSubject.ChangePin,
        ApprovalInAdvance.AddPasskey => ApprovalSubject.AddPasskey,
        ApprovalInAdvance.RemovePasskey => ApprovalSubject.RemovePasskey,
        _ => throw new ArgumentOutOfRangeException(nameof(what)),
    };

    private static string TextFor(ApprovalInAdvance what, Guid session) => $"{SubjectOf(what)} on {session}";

    private static string NameOf(string secret) => $"approval/{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)))}";
}
