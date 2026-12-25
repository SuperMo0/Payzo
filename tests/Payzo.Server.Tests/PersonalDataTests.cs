using Payzo.Server.Operations;

namespace Payzo.Server.Tests;

/// <summary>Which text counts as personal data, for the server and the telemetry collector.</summary>
public sealed class PersonalDataTests
{
    // Every group but the first could be a part of a phone number.
    private const string Id = "01a2b3c4-9876-7654-9876-543210987654";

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
        Assert.Equal($"{Id} **** {Id}", PersonalData.Mask($"{Id} {number} {Id}", []));
        Assert.Equal($"{Id}-****-{Id}", PersonalData.Mask($"{Id}-{number}-{Id}", []));
        Assert.Equal($"****{Id}", PersonalData.Mask($"{number}{Id}", []));
    }

    [Theory]
    [InlineData("2026-12-22T01:57:13.835Z")]
    [InlineData("1797904467000000000")]
    [InlineData("0af7651916cd43dd8448eb211c80319c")]
    [InlineData("Executed DbCommand (934.38123ms) on 93.184.216.34:5432")]
    [InlineData("Attempt 9123456 01a2b3c4-d5e6-7f01-8a2b-3c4d5e6f7a8b")]
    public void Times_ids_and_addresses_stay_readable(string text)
    {
        Assert.Equal(text, PersonalData.Mask(text, []));
    }

    [Fact]
    public void An_id_stays_whole_wherever_it_stands()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var hour = 0; hour < 10_000; hour++)
        {
            // Our own, and what .NET gives its keys.
            foreach (var id in (Guid[])[Guid.CreateVersion7(start.AddHours(hour)), Guid.NewGuid()])
            {
                var text = $"Customer {id} {id}/{id}, /people?next=%2Fid%3D{id}";
                Assert.Equal(text, PersonalData.Mask(text, []));
            }
        }
    }

    [Theory]
    [InlineData("Phone")]
    [InlineData("name")]
    [InlineData("CustomerName")]
    [InlineData("recipient.name")]
    [InlineData("EmailAddress")]
    [InlineData("mail.to")]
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
