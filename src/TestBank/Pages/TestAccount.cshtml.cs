using System.Security.Claims;
using BankGateway.Linking;
using BankGateway.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using TestBank.Core;
using TestBank.SignIn;

namespace TestBank.Pages;

/// <summary>Where a real bank would ask for a password, this one opens an account with one tap.</summary>
[Authorize(AuthenticationSchemes = TestSignIn.Visitor)]
internal sealed class TestAccountModel(TestAccounts accounts, IOptions<GatewaySettings> settings) : PageModel
{
    public BankSettings Bank => settings.Value.Banks.Single(bank => bank.Id == User.FindFirstValue(TestSignIn.BankClaim));

    public IReadOnlyList<TestAccount> Opened { get; private set; } = [];

    public bool CanOpen { get; private set; }

    public TestAccounts Accounts => accounts;

    /// <summary>The end of the number, so that people see it is theirs.</summary>
    public string PhoneEnding => PhoneNumber[^3..];

    private string PhoneNumber => User.FindFirstValue(TestSignIn.PhoneClaim)!;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Opened = await accounts.OfAsync(Bank.Id, PhoneNumber, cancellationToken);
        CanOpen = await accounts.CanOpenAsync(PhoneNumber, cancellationToken);
    }

    /// <summary>One tap opens an account and chooses it for the app that the person came from.</summary>
    public async Task<IActionResult> OnPostOpenAsync(string? back, CancellationToken cancellationToken) =>
        await ChooseAsync(await accounts.OpenAsync(Bank.Id, PhoneNumber, cancellationToken), back, cancellationToken);

    /// <summary>Chooses one that is there already.</summary>
    public async Task<IActionResult> OnPostChooseAsync(string? back, string? account, CancellationToken cancellationToken)
    {
        var opened = await accounts.OfAsync(Bank.Id, PhoneNumber, cancellationToken);
        return await ChooseAsync(opened.SingleOrDefault(one => one.Number == account), back, cancellationToken);
    }

    /// <summary>The person doesn't want to, or has as many accounts as they can at other banks. The gateway sends them back.</summary>
    public Task<IActionResult> OnPostCancelAsync(string? back) => AnswerAsync(new Claim(SignInRequest.DeclinedClaim, "yes"), back);

    private async Task<IActionResult> ChooseAsync(TestAccount? account, string? back, CancellationToken cancellationToken)
    {
        if (account is null)
        {
            return RedirectToPage(new { back }); // the page says which accounts there are, and how many there can be
        }

        return Url.IsLocalUrl(back)
            ? await AnswerAsync(new Claim(SignInRequest.LinkClaim, await accounts.LinkAsync(Bank.Id, account.Number, cancellationToken)), back)
            : BadRequest();
    }

    private async Task<IActionResult> AnswerAsync(Claim answer, string? back)
    {
        if (!Url.IsLocalUrl(back))
        {
            return BadRequest();
        }

        await HttpContext.SignInAsync(TestSignIn.Person, TestSignIn.As(TestSignIn.Person, answer));
        await HttpContext.SignOutAsync(TestSignIn.Visitor);
        return LocalRedirect(back);
    }
}
