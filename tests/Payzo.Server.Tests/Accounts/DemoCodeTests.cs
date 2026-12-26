using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;

namespace Payzo.Server.Tests.Accounts;

/// <summary>A demo sends no codes. The page of whoever asked for one shows it, and nobody else sees it.</summary>
public sealed partial class DemoCodeTests(PayzoServer server)
{
    private readonly string _number = Browser.NewNumber();

    private PayzoServer.RunningServer StartDemo() =>
        server.Start(settings: [(WebHostDefaults.EnvironmentKey, "Staging"), ("SignIn:CodeSender", "Screen"), server.RedisOfItsOwn]);

    [Fact]
    public async Task Whoever_asks_for_a_code_sees_it_and_signs_up_with_it()
    {
        await using var demo = StartDemo();
        var visitor = new Browser(demo.Http);
        var first = await visitor.GetAsync("/sign-in");
        Assert.Matches(ANumber, TextOf(first));
        Assert.NotEqual(TextOf(first), TextOf(await visitor.GetAsync("/sign-in"))); // another number each time

        var asked = await visitor.AskForCodeAsync(_number);

        var code = CodeIn(asked);
        Assert.Contains(code, TextOf(await visitor.GetAsync("/sign-in")), StringComparison.Ordinal); // also after a reload
        Assert.Empty(Browser.CodesOf(_number)); // Telegram heard nothing
        var proven = await visitor.CheckCodeAsync(code);
        Assert.Equal("choosePin", proven.Step);
        Assert.Null(proven.Body.GetProperty("demoText").GetString());
    }

    [Fact]
    public async Task Nobody_sees_the_code_of_somebody_else_with_the_same_number()
    {
        await using var demo = StartDemo();
        var (one, other) = (new Browser(demo.Http), new Browser(demo.Http));
        var code = CodeIn(await one.AskForCodeAsync(_number));

        Assert.DoesNotContain(code, TextOf(await other.GetAsync("/sign-in")), StringComparison.Ordinal);
        var another = CodeIn(await other.AskForCodeAsync(_number));

        Assert.Contains(code, TextOf(await one.GetAsync("/sign-in")), StringComparison.Ordinal);
        Assert.Contains(another, TextOf(await other.GetAsync("/sign-in")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_speaks_the_language_of_the_app()
    {
        await using var demo = StartDemo();
        var visitor = new Browser(demo.Http);
        Assert.StartsWith("هذا عرض تجريبي", TextOf(await visitor.GetAsync("/sign-in")), StringComparison.Ordinal);

        visitor.Headers["Accept-Language"] = "en";

        Assert.StartsWith("This is a demo", TextOf(await visitor.GetAsync("/sign-in")), StringComparison.Ordinal);
        Assert.StartsWith("This is a demo", TextOf(await visitor.AskForCodeAsync(_number)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Where_codes_are_really_sent_nothing_shows_one()
    {
        var person = new Browser(server.Http);

        Assert.Null(TextOf(await person.GetAsync("/sign-in")));
        Assert.Null(TextOf(await person.AskForCodeAsync(_number)));
        Assert.Null(TextOf(await person.GetAsync("/sign-in")));
    }

    private static string? TextOf(Answer answer) => answer.Body.GetProperty("demoText").GetString();

    private static string CodeIn(Answer answer) => SixDigits().Match(TextOf(answer)!).Value;

    private const string ANumber = "0944 [0-9]{3} [0-9]{3}";

    [GeneratedRegex("[0-9]{6}")]
    private static partial Regex SixDigits();
}
