namespace Payzo.Server.Tests;

/// <summary>What the server prints is kept by whoever runs it, so it holds no personal data.</summary>
public sealed class ConsoleTests(PayzoServer server)
{
    private const string AddressWithAPhoneNumber = "/api/v1/welcome?phone=0944123456";

    [Fact]
    public async Task The_addresses_people_open_are_not_printed()
    {
        var printed = await server.PrintedWhenCallingAsync(AddressWithAPhoneNumber);

        Assert.Contains("Application started", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/v1/welcome", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_phone_number_that_reaches_the_log_anyway_is_masked()
    {
        var printed = await server.PrintedWhenCallingAsync(
            AddressWithAPhoneNumber, ("Logging__LogLevel__Microsoft.AspNetCore.Hosting", "Information"));

        Assert.Contains("/api/v1/welcome?phone=****", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("944123456", printed, StringComparison.Ordinal);
    }
}
