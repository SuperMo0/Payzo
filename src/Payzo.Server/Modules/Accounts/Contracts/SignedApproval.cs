namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// What a phone signed after Face ID or a fingerprint, with everything that somebody needs to check it later without Payzo. Only an approval of a
/// payment has one, and it goes to the payer's bank (docs/adr/0004-bank-connection.md). The names are those of the W3C, and every value but the last is base64url.
/// </summary>
/// <param name="Id">What the phone calls its key.</param>
/// <param name="PublicKey">The key that checks the signature (COSE, RFC 9052).</param>
/// <param name="ClientDataJSON">What the browser was asked, with the challenge in it, and by which page.</param>
/// <param name="AuthenticatorData">For which domain the key is, and that the phone has checked the person.</param>
/// <param name="Signature">Over the authenticator data and a hash of the client data.</param>
/// <param name="Salt">The secret number in the text whose hash is the end of the challenge.</param>
/// <param name="Until">The moment in that text, after which nobody could approve the payment any more. The payment itself doesn't have it.</param>
internal sealed record SignedApproval(string Id, string PublicKey, string ClientDataJSON, string AuthenticatorData, string Signature, string Salt, string Until)
{
    /// <summary>Nothing of it, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}
