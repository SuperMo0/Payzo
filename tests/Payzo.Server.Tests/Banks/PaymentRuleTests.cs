namespace Payzo.Server.Tests.Banks;

/// <summary>
/// How somebody says in the settings which of the seven rules a connection has shown, and how they stop a bank (ADR 0008). These run the
/// server as its own program, because a slip here would let money go to a bank that everybody believes is stopped.
/// </summary>
public sealed class PaymentRuleTests(PayzoServer server)
{
    /// <summary>A name that .NET doesn't know could be left out without a word. Then somebody would believe that they have said something.</summary>
    [Theory]
    [InlineData("KeepsRules:RemembersPayment", "false", "'RemembersPayment'")] // it is called RemembersPayments
    [InlineData("KeepsRules:6", "LinesCanBeRecognised", "'6'")] // as it was before: a list, where a later place only changes some entries
    [InlineData("KeepsRules", "false", "Gateways:0:KeepsRules is no list and no single yes or no")]
    public async Task The_server_does_not_start_with_a_rule_that_nobody_knows(string setting, string value, string says)
    {
        var printed = await server.RefusesToStartAsync(($"Banks:Gateways:0:{setting}", value));

        Assert.Contains(says, printed, StringComparison.Ordinal);
    }

    /// <summary>An empty list in a later file reads like this. The seven from the earlier place would still count.</summary>
    [Fact]
    public async Task The_server_does_not_start_when_a_later_place_takes_all_rules_away_at_once() =>
        Assert.Contains(
            "Gateways:0:KeepsRules is no list and no single yes or no", await server.RefusesToStartWithAsync("--Banks:Gateways:0:KeepsRules="), StringComparison.Ordinal);

    /// <summary>
    /// A later file has another gateway at the first position. .NET puts the two together, so the new one would have all seven rules of the old
    /// one, although nobody has said yes to any of them.
    /// </summary>
    [Fact]
    public async Task The_server_does_not_start_when_two_places_mean_two_gateways_by_the_same_position() =>
        Assert.Contains(
            "Banks:Gateways:0 is \"test-banks\" in one place of the settings and \"new-bank\" in another",
            await server.RefusesToStartWithAsync("--Banks:Gateways:0:Id=new-bank", "--Banks:Gateways:0:Banks:0:Id=new"), StringComparison.Ordinal);

    /// <summary>An empty list in a later file changes nothing, and whoever wrote it believes that the bank is gone.</summary>
    [Theory]
    [InlineData("Banks:Gateways")]
    [InlineData("Banks:Gateways:0:Banks")]
    public async Task The_server_does_not_start_when_a_later_place_has_an_empty_list_of_banks(string list) =>
        Assert.Contains($"{list} is empty in one place of the settings", await server.RefusesToStartWithAsync($"--{list}="), StringComparison.Ordinal);

    /// <summary>One line, from wherever it comes, and the others stay as they are. The log says whether it has worked.</summary>
    [Fact]
    public async Task One_setting_stops_a_bank_and_the_log_says_so()
    {
        var before = await server.PrintedWhenCallingAsync("/health/live");
        Assert.Contains("Payments can start and end at the banks behind test-banks (Banks:Gateways:0): jasmine, cloud.", before, StringComparison.Ordinal);

        var after = await server.PrintedWhenCallingAsync("/health/live", ("Banks:Gateways:0:KeepsRules:RemembersPayments", "false"), ("Banks:Gateways:0:KeepsRules:FinalStatusStays", "false"));
        Assert.Contains(
            "No payment starts or ends at the banks behind test-banks (Banks:Gateways:0): jasmine, cloud. It hasn't shown RemembersPayments, FinalStatusStays.",
            after, StringComparison.Ordinal);
        Assert.DoesNotContain("Payments can start and end", after, StringComparison.Ordinal);
    }
}
