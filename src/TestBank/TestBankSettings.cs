using System.ComponentModel.DataAnnotations;

namespace TestBank;

/// <summary>What is special about a bank for trying things out. The gateway has its own settings.</summary>
internal sealed class TestBankSettings
{
    public const string Section = "TestBank";

    /// <summary>The PostgreSQL database of the pretend core system, as the bank's own pages use it.</summary>
    [Required]
    public string CoreDatabase { get; init; } = "";

    /// <summary>The same database, for the gateway's adapter. Its user finds only accounts that a customer has linked.</summary>
    [Required]
    public string CoreDatabaseForGateway { get; init; } = "";

    /// <summary>How many test accounts somebody can open with one phone number, at all banks here together.</summary>
    [Range(1, 100)]
    public int MostAccounts { get; init; } = 4;

    /// <summary>How much test money a new account has, in lira.</summary>
    [Range(0, 100_000_000)]
    public int OpeningMoney { get; init; } = 250_000;

    /// <summary>
    /// How much the gateway can move from one account in a day, in lira. It is the bank's own limit, for the day when somebody
    /// takes over a partner or the gateway, so it is higher than what a partner lets its customers send.
    /// </summary>
    [Range(1, 100_000_000)]
    public int MostADayFromAccount { get; init; } = 250_000;

    /// <summary>The same for all accounts of a bank together.</summary>
    [Range(1, 1_000_000_000)]
    public int MostADayFromAll { get; init; } = 100_000_000;

    /// <summary>The banks, by id, that don't tell anybody how old their customers are.</summary>
    public string[] KeepAgePrivate { get; init; } = [];

    /// <summary>
    /// Where somebody can tell the bank to be difficult: slow, silent, or one that refuses or sends money back. The controls have this port to
    /// themselves, and no program in front may serve it. 0 means that there are none. In production there never are.
    /// </summary>
    [Range(0, 65_535)]
    public int ControlsPort { get; init; }

    /// <summary>
    /// Whether other computers reach the controls too. They need no password, so by themselves they are only for programs on the bank's own
    /// computer. compose.yaml says yes, because there each container is a computer of its own.
    /// </summary>
    public bool ControlsForOtherComputers { get; init; }
}
