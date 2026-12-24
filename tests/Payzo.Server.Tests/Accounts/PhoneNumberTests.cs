using System.Net;

namespace Payzo.Server.Tests.Accounts;

/// <summary>Which numbers can have an account, and how people may type them.</summary>
public sealed class PhoneNumberTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    [Theory]
    [InlineData("0944 {0} {1}")]
    [InlineData("944{0}{1}")]
    [InlineData("+963 944 {0} {1}")]
    [InlineData("00963944{0}{1}")]
    [InlineData("963944{0}{1}")]
    [InlineData("+963 0944 {0} {1}")]
    [InlineData("(0944) {0}-{1}")]
    [InlineData("\u200e0944\u00a0{0} {1}\u202c")] // copied from a chat, with invisible marks
    public async Task People_type_a_number_in_many_ways(string typed)
    {
        var digits = Browser.NewNumber()[^6..];
        var number = $"+963944{digits}";

        var answer = await _browser.AskForCodeAsync(string.Format(null, typed, digits[..3], digits[3..]));

        Assert.Equal(("code", number), (answer.Step, answer.Body.GetProperty("phone").GetString()));
        Assert.Single(Browser.CodesOf(number));
    }

    [Theory]
    [InlineData('٠')] // Arabic digits
    [InlineData('۰')] // Persian digits
    public async Task People_type_a_number_with_their_own_digits(char zero)
    {
        var number = Browser.NewNumber();
        var typed = string.Concat($"0{number[4..]}".Select(digit => (char)(zero + (digit - '0'))));

        Assert.Equal(number, (await _browser.AskForCodeAsync(typed)).Body.GetProperty("phone").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("0944 12345")] // too short
    [InlineData("0944 123 4567")] // too long
    [InlineData("963944123")] // three are missing, and it isn't 0963 944 123
    [InlineData("٩٦٣ ٩٤٤ ١٢٣")]
    [InlineData("011 234 5678")] // a house in Damascus
    [InlineData("0911 123 456")] // no company has these numbers
    [InlineData("+1 202 555 0123")]
    [InlineData("+961 70 123 456")] // Lebanon
    [InlineData("+971 50 123 4567")]
    [InlineData("0944 CALL ME")]
    public async Task Only_Syrian_mobile_numbers_are_accepted(string typed)
    {
        var answer = await _browser.AskForCodeAsync(typed);

        Assert.Equal((HttpStatusCode.BadRequest, "invalid-phone"), (answer.Status, answer.Problem));
        Assert.Equal("phone", (await _browser.GetAsync("/sign-in")).Step);
    }

    [Fact]
    public async Task The_allowed_country_is_a_setting()
    {
        await using var lebanon = server.Start(settings: ("SignIn:Country", "LB"));
        var browser = new Browser(lebanon.Http);

        Assert.Equal("+96170123456", (await browser.AskForCodeAsync("70 123 456")).Body.GetProperty("phone").GetString());
        Assert.Equal("invalid-phone", (await browser.AskForCodeAsync(Browser.NewNumber())).Problem);
    }

    [Fact]
    public async Task All_ways_to_type_a_number_lead_to_the_same_account()
    {
        var number = await _browser.SignUpWithNewNumberAsync();

        var otherPhone = new Browser(server.Http);
        await otherPhone.AskForCodeAsync($"0{number[4..]}");
        Assert.Equal("verifyPin", (await otherPhone.CheckCodeAsync(Browser.CodesOf(number)[0])).Step);
    }

    [Fact]
    public async Task A_request_without_a_number_is_a_mistake_of_the_caller()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _browser.PostAsync("/sign-in/code", new { botCheck = "unread" })).Status);
    }
}
