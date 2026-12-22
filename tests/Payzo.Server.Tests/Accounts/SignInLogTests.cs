using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Whoever reads the log can see an attack on accounts, and whose account it is, but nothing personal
/// (OWASP ASVS 5, 16.3.1).
/// </summary>
public sealed class SignInLogTests(PayzoServer server)
{
    [Fact]
    public async Task Everything_that_proves_who_somebody_is_leaves_a_line_and_no_personal_data()
    {
        var number = Browser.NewNumber();
        var codes = Array.Empty<string>();

        var printed = await server.PrintedWhileAsync(async http =>
        {
            var phone = new Browser(http);
            await phone.ProveAsync(number);
            await phone.SignUpAsync();
            var otherPhone = new Browser(http);
            await otherPhone.ProveAsync(number);
            await otherPhone.Copy().SignInAsync();
            for (var i = 0; i < 6; i++)
            {
                await otherPhone.SignInAsync("999111");
            }

            var stranger = new Browser(http);
            await stranger.AskForCodeAsync(number);
            codes = await stranger.CodesOfAsync(number);
            for (var i = 0; i < 5; i++)
            {
                await stranger.CheckCodeAsync(codes[0] == "000000" ? "111111" : "000000");
            }

            for (var i = 0; i < 6; i++)
            {
                await new Browser(http).AskForCodeAsync(number);
            }
        });

        var customer = await IdOfAsync(number);
        foreach (var line in (string[])
            [
                "A sign-in code was sent.",
                "A sign-in code was wrong.",
                "A sign-in code was guessed at too often and is of no use any more.",
                "A phone number got too many sign-in codes and has to wait.",
                $"Customer {customer} signed up.",
                $"Customer {customer} signed in.",
                $"Customer {customer} typed a wrong PIN.",
                $"Customer {customer} typed too many wrong PINs and has to wait.",
            ])
        {
            Assert.Contains(line, printed, StringComparison.Ordinal);
        }

        foreach (var secret in (string[])[number[4..], Browser.Pin, "999111", .. codes])
        {
            Assert.DoesNotContain(secret, printed, StringComparison.Ordinal);
        }
    }

    private async Task<Guid> IdOfAsync(string number)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<CustomerDirectory>().FindIdAsync(new(number), TestContext.Current.CancellationToken);
        return Assert.NotNull(id);
    }
}
