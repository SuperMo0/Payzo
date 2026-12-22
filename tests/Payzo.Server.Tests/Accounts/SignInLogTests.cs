using Payzo.Server.Operations;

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
        var (number, flooded, broken) = (Browser.NewNumber(), Browser.NewNumber(), Browser.NewNumber());
        var codes = Array.Empty<string>();
        var changed = "";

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
            codes = Browser.CodesOf(number);
            for (var i = 0; i < 5; i++)
            {
                await stranger.CheckCodeAsync(codes[0] == "000000" ? "111111" : "000000");
            }

            await new Browser(http).AskForCodeAsync(number, receivedCode: "000000");
            await new Browser(http).AskForCodeAsync(number);
            for (var i = 0; i < 6; i++)
            {
                await new Browser(http).AskForCodeAsync(flooded);
            }

            PretendTelegram.Shared.Treat(broken, TelegramMood.NoMoney);
            await new Browser(http).AskForCodeAsync(broken);
            await new Browser(http).PostAsync("/sign-in/code", new { phone = broken, botCheck = "nonsense" });
            using var report = PretendTelegram.Report("{}", DateTimeOffset.UtcNow, token: "somebody else's");
            using var refused = await http.SendAsync(report, TestContext.Current.CancellationToken);

            var hurried = new Browser(http);
            await hurried.ProveAsync(Browser.NewNumber());
            for (var i = 0; i < 21; i++) // more than ten in one of two minutes
            {
                await hurried.SignUpAsync("123456");
            }

            var person = new Browser(http);
            changed = await person.SignUpWithNewNumberAsync();
            using var face = await person.TurnOnFaceIdAsync();
            await person.UnlockAsync();
            face.Origin = "https://evil.example\nCustomer made up";
            await person.UnlockAsync(face);
            await person.ApproveAsync("changePin");
            await person.SendAsync(HttpMethod.Put, "/me/pin", new { pin = "730264" });
            var its = $"customer_id = '{await server.IdOfAsync(changed)}'";
            await server.AskAsync($"update accounts.passkeys set data = 'changed' where {its}; update accounts.sessions set active_at = 'changed' where {its}");
            face.Origin = "https://payzo.example";
            await person.UnlockAsync(face);
            await person.UnlockAsync("730264");
            await person.ApproveAsync("removePasskey", "730264");
            await person.SendAsync(HttpMethod.Delete, "/me/passkey");

            await server.AskAsync($"update accounts.sessions set ticket = 'changed' where customer_id = '{await server.IdOfAsync(number)}'");
            await phone.GetAsync("/me");
        });

        var customer = await server.IdOfAsync(number);
        var other = await server.IdOfAsync(changed);
        foreach (var line in (string[])
            [
                "A sign-in code was sent.",
                "A sign-in code was wrong.",
                "A sign-in code was guessed at too often and is of no use any more.",
                "A phone number got too many sign-in codes and has to wait.",
                "Somebody asked for a sign-in code and got none: TooManyWrongCodes.",
                "Somebody asked for a sign-in code and got none: WrongReceivedCode.",
                "Somebody asked for a sign-in code and got none: BotCheck.",
                "Somebody asked for a sign-in code and got none: NotSent.",
                "Telegram didn't send a sign-in code: BALANCE_NOT_ENOUGH.",
                "Something that says it is Telegram sent a report without a good signature or a recent time.",
                $"Customer {customer} signed up.",
                $"Customer {customer} signed in.",
                $"Customer {customer} typed a wrong PIN.",
                $"Customer {customer} can't pay until they choose a new PIN: the fifth wrong one was typed.",
                $"Customer {customer} typed too many wrong PINs and has to wait.",
                "A phone number was used for too many PINs within a minute and has to wait.",
                "The ticket of session ",
                $"Customer {other} approved: unlock",
                $"Customer {other} approved: change-pin",
                $"Customer {other} chose a new PIN.",
                $"Customer {other} turned Face ID on for a phone.",
                $"Customer {other} turned Face ID off for a phone.",
                $"A passkey didn't fit customer {other}: The authenticator response had an invalid origin 'https://evil.example Customer made up'.",
                "The data of passkey ",
                "The time of last use of session ",
            ])
        {
            // One id in a hundred has digits like a phone number in it, and those are masked too.
            Assert.Contains(PersonalData.Mask(line, []), printed, StringComparison.Ordinal);
        }

        foreach (var secret in (string[])[number[4..], flooded[4..], broken[4..], changed[4..], PretendTelegram.Token, Browser.Pin, "730264", "999111", .. codes])
        {
            Assert.DoesNotContain(secret, printed, StringComparison.Ordinal);
        }
    }
}
