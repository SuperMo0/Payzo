using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Banks.Connections;

/// <summary>What a bank can do for Payzo. The app offers only that.</summary>
internal enum BankAbility
{
    /// <summary>Says how much is in an account now.</summary>
    LiveBalance,

    /// <summary>Says whose account a number is, with most of the name hidden.</summary>
    FindName,

    /// <summary>Says within seconds how a payment ended.</summary>
    InstantAnswer,
}

/// <summary>A bank that people can choose.</summary>
/// <param name="Id">A short name for programs, such as <c>jasmine</c>. It is saved with every linked account, so it never changes.</param>
internal sealed record Bank(string Id, string ArabicName, string EnglishName, IReadOnlyList<BankAbility> Abilities)
{
    /// <summary>In the language the app asks for.</summary>
    public string Name => RequestLanguage.Current == RequestLanguage.English ? EnglishName : ArabicName;
}
