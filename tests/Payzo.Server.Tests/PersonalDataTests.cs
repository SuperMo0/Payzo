using Payzo.Server.Operations;

namespace Payzo.Server.Tests;

/// <summary>Which text counts as personal data, for the server and the telemetry collector.</summary>
public sealed class PersonalDataTests
{
    [Theory]
    [InlineData("0944123456")]
    [InlineData("944123456")]
    [InlineData("+963944123456")]
    [InlineData("00963944123456")]
    [InlineData("963 0944 123 456")]
    [InlineData("+963 94 412 3456")]
    [InlineData("+963 (0)944-123-456")]
    [InlineData("%2B963%20944%20123%20456")]
    [InlineData("٠٩٤٤١٢٣٤٥٦")]
    [InlineData("+٩٦٣ ٩٤٤ ١٢٣ ٤٥٦")]
    public void Every_way_to_write_a_Syrian_mobile_number_is_masked(string number)
    {
        Assert.Equal("call **** now", PersonalData.Mask($"call {number} now", []));
        Assert.Equal("phone=****", PersonalData.Mask($"phone={number}", []));
        Assert.Equal("****, ****", PersonalData.Mask($"{number}, {number}", []));
    }

    [Theory]
    [InlineData("2026-12-22T01:57:13.835Z")]
    [InlineData("1797904467000000000")]
    [InlineData("0af7651916cd43dd8448eb211c80319c")]
    [InlineData("Executed DbCommand (934.38123ms) on 93.184.216.34:5432")]
    public void Times_ids_and_addresses_stay_readable(string text)
    {
        Assert.Equal(text, PersonalData.Mask(text, []));
    }

    [Theory]
    [InlineData("Phone")]
    [InlineData("name")]
    [InlineData("CustomerName")]
    [InlineData("recipient.name")]
    [InlineData("AccountNumber")]
    [InlineData("BankAccount")]
    [InlineData("Code")]
    [InlineData("SmsCode")]
    [InlineData("Pin")]
    [InlineData("payment_pin")]
    [InlineData("RefreshToken")]
    [InlineData("client.address")]
    [InlineData("network.peer.address")]
    public void A_value_is_masked_when_its_name_says_it_is_personal(string name)
    {
        Assert.Equal("got **** at 5", PersonalData.Mask("got 481516 at 5", [new(name, 481516), new("Hour", 5)]));
    }

    [Theory]
    [InlineData("service.name")]
    [InlineData("server.address")]
    [InlineData("code.function.name")]
    [InlineData("http.response.status_code")]
    [InlineData("Mapping")]
    public void Technical_names_are_not_personal(string name)
    {
        Assert.Equal("got 200", PersonalData.Mask("got 200", [new(name, 200)]));
    }
}
