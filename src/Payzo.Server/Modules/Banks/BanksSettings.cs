using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BankMessages;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Banks;

/// <summary>Which banks Payzo reaches, and how. Checked when the server starts.</summary>
internal sealed class BanksSettings
{
    public const string Section = "Banks";

    /// <summary>
    /// The page of the app to which banks send people back, without its last part, which names the connection. A deployed app
    /// has one address. On a developer's computer it has two, and people return to the one they came from.
    /// </summary>
    [MinLength(1)]
    public Uri[] ReturnAddresses { get; init; } = [];

    /// <summary>How often one customer can start a link in an hour.</summary>
    [Range(1, 1000)]
    public int MostLinksAnHour { get; init; } = 10;

    /// <summary>How often one customer can look at their balances in an hour. It protects the banks.</summary>
    [Range(1, 10_000)]
    public int MostBalancesAnHour { get; init; } = 300;

    /// <summary>
    /// How many messages a bank can bring by itself in a minute, through each connection. Every one of them is kept, and the bank sends what was
    /// too much again later. Only messages with its signature count, so nobody else can use this up.
    /// </summary>
    [Range(1, 1_000_000)]
    public int MostMessagesAMinute { get; init; } = 600;

    /// <summary>
    /// How many messages in a minute can come from one address on the internet that aren't the word of the bank they claim to be from, or of which
    /// nobody can say it now.
    /// </summary>
    [Range(1, 1_000_000)]
    public int MostFalseMessagesAMinute { get; init; } = 30;

    /// <summary>
    /// How long a bank has to answer everything that one tap of a person needs. The app itself waits ten seconds, and
    /// Payzo needs a little of that too.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:00:10")]
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(7);

    /// <summary>Banks and networks that Payzo reaches through a gateway (<see cref="GatewaySettings"/>).</summary>
    public GatewaySettings[] Gateways { get; init; } = [];

    /// <summary>
    /// Where the banks of a connection send somebody back who is at this address of the app now. Each connection has a page
    /// of its own, so an answer can't pass for one of another bank (RFC 9700, section 4.4.2).
    /// </summary>
    public Uri ReturnAddressFor(HttpRequest request, IBankConnection connection)
    {
        var page = ReturnAddresses.FirstOrDefault(address => address.GetLeftPart(UriPartial.Authority) == request.Headers.Origin) ?? ReturnAddresses[0];
        return new Uri($"{page.AbsoluteUri.TrimEnd('/')}/{connection.Id}");
    }

    internal sealed class Validator(IHostEnvironment environment, IConfiguration all) : IValidateOptions<BanksSettings>
    {
        public ValidateOptionsResult Validate(string? name, BanksSettings options)
        {
            var banks = options.Gateways.SelectMany(gateway => gateway.Banks).ToList();
            string[] wrong =
            [
                .. options.ReturnAddresses.Where(address => !IsSafe(address)).Select(_ => "ReturnAddresses have to begin with https"),
                .. from gateway in options.Gateways
                   where gateway.Issuer is null || gateway.ServerAddress is null || !IsSafe(gateway.Issuer) || !IsSafe(gateway.ServerAddress)
                   select $"Gateways: {gateway.Id} needs an Issuer and a ServerAddress, both with https",
                .. from gateway in options.Gateways
                   where gateway.Certificate.Length > 0 && WhatIsWrong(gateway.Certificate) is not null
                   select $"Gateways: the Certificate of {gateway.Id} {WhatIsWrong(gateway.Certificate)}",
                .. options.Gateways.CountBy(gateway => gateway.Id).Where(id => id.Value > 1 || id.Key.Length == 0).Select(id => $"Gateways: the Id \"{id.Key}\" is missing or used twice"),
                .. options.Gateways.Where(gateway => gateway.Id.Length > 0 && (!AuditWord.IsOurs(gateway.Id) || gateway.Id.Contains('/', StringComparison.Ordinal))).Select(gateway => $"Gateways: \"{gateway.Id}\" needs an Id of small letters, hyphens and at most four digits, because it stands in addresses, and in the audit log for good"),
                .. banks.CountBy(bank => bank.Id).Where(id => id.Value > 1 || id.Key.Length == 0).Select(id => $"Gateways: the bank \"{id.Key}\" is missing or there twice"),
                .. from gateway in options.Gateways
                   from problem in WhatIsWrong(gateway.Times)
                   select $"Gateways: the Times of {gateway.Id} {problem}",
                .. from gateway in Written
                   let ids = IdsOf(gateway)
                   where ids.Count > 1
                   select $"Gateways:{gateway.Key} is \"{ids[0]}\" in one place of the settings and \"{ids[1]}\" in another. Give the new one a position of its own, or it would have the rules of the other one",
                .. from list in (string[])[$"{Section}:{nameof(Gateways)}", .. Written.Select(gateway => $"{gateway.Path}:{nameof(GatewaySettings.Banks)}")]
                   where all.GetSection(list).GetChildren().Any() && IsEmptySomewhere(list)
                   select $"{list[(Section.Length + 1)..]} is empty in one place of the settings. That takes no bank away that another place names. To stop one, say no to one of its {nameof(GatewaySettings.KeepsRules)}",
                .. from gateway in Written
                   where IsEmptySomewhere($"{gateway.Path}:{nameof(GatewaySettings.KeepsRules)}")
                   select $"Gateways:{gateway.Key}:{nameof(GatewaySettings.KeepsRules)} is no list and no single yes or no. Say true or false to each rule by its name, such as {nameof(GatewaySettings.KeepsRules)}:{nameof(PaymentRules.RemembersPayments)}",
                .. banks.Where(bank => !AuditWord.IsOurs(bank.Id) || bank.Id.Contains('/', StringComparison.Ordinal)).Select(bank => $"Gateways: the bank \"{bank.Id}\" needs an Id of small letters, hyphens and at most four digits, because it stands in the ledger and in the audit log for good"),
                .. options.Gateways.Select(gateway => gateway.IsTest).Distinct().Skip(1).Select(_ => "Gateways: test money and real money can't be in the same Payzo"),
            ];
            return wrong is [] ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(wrong.Select(one => $"{Section}:{one}."));
        }

        /// <summary>The gateways as they stand in the settings, from all places together, each with its position.</summary>
        private IEnumerable<IConfigurationSection> Written => all.GetSection($"{Section}:{nameof(Gateways)}").GetChildren();

        private IEnumerable<IConfigurationProvider> Places => ((IConfigurationRoot)all).Providers;

        /// <summary>
        /// What the places that the settings come from call the gateway at one position. .NET puts all that they say about it together. So if two
        /// of them mean two gateways, the new one gets what the old one has shown, although nobody has said it.
        /// </summary>
        private List<string> IdsOf(IConfigurationSection gateway) =>
            [.. Places.Select(place => place.TryGet($"{gateway.Path}:{nameof(GatewaySettings.Id)}", out var id) ? id : null).OfType<string>().Distinct().Order(StringComparer.Ordinal)];

        /// <summary>
        /// Whether one of these places says something there and names nothing, such as an empty list in a later file. .NET drops that without a
        /// word, and what an earlier place names still counts. So whoever wanted to stop a bank that way would believe that it is stopped.
        /// </summary>
        private bool IsEmptySomewhere(string setting) =>
            Places.Any(place => place.TryGet(setting, out var said) && (!string.IsNullOrEmpty(said) || !place.GetChildKeys([], setting).Any()));

        private bool IsSafe(Uri address) => address.IsAbsoluteUri && (address.Scheme == Uri.UriSchemeHttps || environment.IsDevelopment());

        private static IEnumerable<string> WhatIsWrong(PaymentTimes times)
        {
            var problems = new List<ValidationResult>();
            System.ComponentModel.DataAnnotations.Validator.TryValidateObject(times, new ValidationContext(times), problems, validateAllProperties: true);
            foreach (var problem in problems)
            {
                yield return $"are wrong: {problem.ErrorMessage}";
            }

            // An instruction that was sent at the last moment counts for as long as any message does, and clocks differ.
            if (times.UnknownCountsAfter < times.SendFor + SignedMessages.CountsFor + (2 * SignedMessages.ClocksDiffer))
            {
                yield return $"are wrong: {nameof(PaymentTimes.UnknownCountsAfter)} has to be later than the end of the last instruction";
            }
        }

        private string? WhatIsWrong(string pem)
        {
            try
            {
                using var certificate = X509Certificate2.CreateFromPem(pem);
                return certificate.Subject.Contains("local-only", StringComparison.Ordinal) && !environment.IsDevelopment()
                    ? "is one of the public ones for a developer's own computer" : null;
            }
            catch (CryptographicException)
            {
                return "is not a certificate in PEM";
            }
        }
    }
}

/// <summary>A program at a bank, or at a network of banks, that speaks FAPI 2.0 as ADR 0004 says.</summary>
internal sealed class GatewaySettings
{
    /// <summary>A short name for the log and for the address to which people come back.</summary>
    public string Id { get; init; } = "";

    /// <summary>Whether the money there is only for trying things out.</summary>
    public bool IsTest { get; init; }

    /// <summary>What the gateway calls itself. It is also where people go with their browser.</summary>
    public Uri? Issuer { get; init; }

    /// <summary>Where Payzo's servers go, with their certificate.</summary>
    public Uri? ServerAddress { get; init; }

    /// <summary>What the gateway calls Payzo.</summary>
    public string ClientId { get; init; } = "payzo";

    /// <summary>The certificate that the gateway's address has to show, in PEM. Empty if one that every browser trusts will do.</summary>
    public string Certificate { get; init; } = "";

    /// <summary>One bank, or all those of a network.</summary>
    public BankAtGateway[] Banks { get; init; } = [];

    /// <summary>
    /// The rules for payments that this gateway has shown to keep. Without all seven, people can link an account here and see it, and nobody
    /// pays from it or gets money there. Whoever wants to stop these banks says no to one of them, in any place that comes after this one.
    /// </summary>
    public PaymentRules KeepsRules { get; init; } = new();

    /// <summary>How patient Payzo is with these banks when it pays.</summary>
    public PaymentTimes Times { get; init; } = new();
}

/// <param name="Id">The same as in the gateway's own settings.</param>
/// <param name="Abilities">Missing for a bank that can do nothing but link accounts.</param>
internal sealed record BankAtGateway(string Id, string ArabicName, string EnglishName, BankAbility[]? Abilities);
