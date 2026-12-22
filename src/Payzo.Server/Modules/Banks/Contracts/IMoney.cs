namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>What kind of money moves in this Payzo.</summary>
internal interface IMoney
{
    /// <summary>True while Payzo runs on test banks. Everything a person sees has to say so.</summary>
    bool IsTest { get; }
}
