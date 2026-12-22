namespace Payzo.Server.Tests;

/// <summary>What the server prints is kept by whoever runs it, so it holds no personal data.</summary>
public sealed class ConsoleTests(PayzoServer server)
{
    private const string Id = "01a2b3c4-9876-7654-9876-543210987654";
    private const string AddressWithAPhoneNumber = $"/api/v1/welcome?phone=0944123456&customer={Id}";

    [Fact]
    public async Task The_addresses_people_open_are_not_printed()
    {
        var printed = await server.PrintedWhenCallingAsync(AddressWithAPhoneNumber);

        Assert.Contains("Application started", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/v1/welcome", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_phone_number_that_reaches_the_log_anyway_is_masked_and_an_id_is_not()
    {
        var printed = await server.PrintedWhenCallingAsync(
            AddressWithAPhoneNumber, ("Logging__LogLevel__Microsoft.AspNetCore.Hosting", "Information"));

        Assert.Contains($"/api/v1/welcome?phone=****&customer={Id}", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("944123456", printed, StringComparison.Ordinal);
    }
}
