using BankMessages;

namespace Payzo.Server.Modules.Banks.Keys;

internal static class GetBankKeys
{
    /// <summary>
    /// Where banks find the keys that check Payzo's signatures (RFC 7517). They are public halves, so everybody may see
    /// them. The app has no use for them, so they aren't in its description of the API.
    /// </summary>
    public static void MapGetBankKeys(this IEndpointRouteBuilder api) =>
        api.MapGet("/bank-keys", (IBankingKeys keys) => MessageKeys.Publish(keys.AllForMessages))
            .AllowAnonymous()
            .ExcludeFromDescription();
}
