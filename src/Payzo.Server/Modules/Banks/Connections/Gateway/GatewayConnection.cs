using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using OpenIddict.Client.AspNetCore;
using Payzo.Server.Operations;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Client.OpenIddictClientEvents;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <summary>
/// Reaches a bank, or a network of banks, through a gateway that speaks FAPI 2.0. OpenIddict does the protocol: pushed
/// requests, PKCE, the state, checking <c>iss</c> and the tokens, and showing Payzo's certificate.
/// </summary>
/// <remarks>
/// ASP.NET Core's <c>ChallengeAsync</c> and <c>AuthenticateAsync</c> would start OpenIddict too. But they answer with
/// redirects, and read what came back from the address of the request itself. Our app speaks JSON and has a page of its own
/// for the way back, so this gives OpenIddict's steps what they need.
/// </remarks>
internal sealed class GatewayConnection(
    GatewaySettings gateway, IOpenIddictClientFactory transactions, IOpenIddictClientDispatcher dispatcher, OpenIddictClientService client,
    IHttpClientFactory http, ILogger<GatewayConnection> logger) : IBankConnection
{
    /// <summary>The permission to see the account and to read its balance.</summary>
    public const string AccountPermission = "account";

    /// <summary>The permission to send payments. Collecting a shop's fee is a third one, which only shops give.</summary>
    public const string PaymentsPermission = "payments";

    /// <summary>Says which bank of a network: in the request, in the state and in the answer.</summary>
    private const string BankName = "bank";

    public string Id => gateway.Id;

    public IReadOnlyList<Bank> Banks { get; } = [.. gateway.Banks.Select(bank => new Bank(bank.Id, bank.ArabicName, bank.EnglishName, bank.Abilities))];

    /// <summary>For questions that aren't part of OAuth: the client with Payzo's certificate.</summary>
    public static string HttpClientFor(string gateway) => $"bank-gateway:{gateway}";

    public async Task<Uri> StartLinkAsync(LinkStart link, HttpContext browser, CancellationToken cancellationToken)
    {
        var transaction = await TransactionForAsync(browser);
        transaction.Properties[typeof(AuthenticationProperties).FullName!] = new AuthenticationProperties
        {
            Items =
            {
                [OpenIddictClientAspNetCoreConstants.Properties.RegistrationId] = gateway.Id,
                [LinkBelongsToThisPerson.CustomerProperty] = link.CustomerId.ToString(),
                [BankName] = link.Bank.Id,
            },
            // These go straight to the bank's server. The state, which passes through the browser, doesn't have them.
            Parameters =
            {
                [BankName] = link.Bank.Id,
                [Parameters.LoginHint] = link.PhoneNumber,
                [Parameters.UiLocales] = RequestLanguage.Current,
            },
        };
        var challenge = new ProcessChallengeContext(transaction)
        {
            CancellationToken = cancellationToken,
            Principal = new ClaimsPrincipal(new ClaimsIdentity()),
            RedirectUri = link.ReturnTo.AbsoluteUri,
            Request = new OpenIddictRequest(),
        };
        await DispatchAsync(challenge);

        // OpenIddict redirects a browser that opened a page. Our app asked for the address, to go there itself.
        var address = new Uri(browser.Response.Headers.Location.ToString());
        browser.Response.Headers.Location = default;
        browser.Response.StatusCode = StatusCodes.Status200OK;
        return address;
    }

    public async Task<LinkedAtBank> FinishLinkAsync(LinkReturn answer, string phoneNumber, HttpContext browser, CancellationToken cancellationToken)
    {
        var transaction = await TransactionForAsync(browser);
        transaction.EndpointType = OpenIddictClientEndpointType.Redirection;
        transaction.RequestUri = answer.ReturnedTo;
        transaction.Request = new OpenIddictRequest { Code = answer.Code, State = answer.State };
        transaction.Request.SetParameter(Parameters.Iss, answer.Issuer);
        transaction.Request.SetParameter(Parameters.Error, answer.Error);
        var link = new ProcessAuthenticationContext(transaction) { CancellationToken = cancellationToken };
        try
        {
            await DispatchAsync(link);
            return await ReadPersonAsync(link, phoneNumber, cancellationToken);
        }
        catch (Exception) when (link.TokenResponse?.RefreshToken is not null)
        {
            // The person has agreed, and the bank has noted it. But nobody will use it now.
            await this.TryGiveBackAsync(link.TokenResponse.RefreshToken, logger);
            throw;
        }
    }

    private async Task<LinkedAtBank> ReadPersonAsync(ProcessAuthenticationContext link, string phoneNumber, CancellationToken cancellationToken)
    {
        var person = link.MergedPrincipal!;
        var asked = link.Properties.GetValueOrDefault(BankName);
        if (link is not { BackchannelAccessToken: { } token, RefreshToken: { } access }
            || person.GetClaim(BankName) != asked
            || Banks.SingleOrDefault(bank => bank.Id == asked) is not { } bank
            || person.GetClaim(Claims.Subject) is not { Length: > 0 and <= 255 } reference
            || person.GetClaim(Claims.Name) is not { Length: > 0 and <= 140 } name
            || person.GetClaim("account_number") is not { Length: > 0 and <= 34 } number)
        {
            throw new BankConnectionException(BankProblem.Refused, "It said too little about the person, or named another bank than the one that was asked.");
        }

        bool? isAdult = bool.TryParse(person.GetClaim("age_over_18"), out var adult) ? adult : null;
        return new(bank, reference, name, isAdult, await PhoneMatchesAsync(token, phoneNumber, cancellationToken), number, access);
    }

    public async Task GiveBackAsync(string access, CancellationToken cancellationToken)
    {
        try
        {
            await client.RevokeTokenAsync(new()
            {
                RegistrationId = gateway.Id,
                Token = access,
                TokenTypeHint = TokenTypeHints.RefreshToken,
                CancellationToken = cancellationToken,
            });
        }
        catch (OpenIddictExceptions.ProtocolException error)
        {
            throw Explain(error.Error, error.ErrorDescription);
        }
    }

    private async Task<bool> PhoneMatchesAsync(string token, string phoneNumber, CancellationToken cancellationToken)
    {
        using var question = new HttpRequestMessage(HttpMethod.Post, new Uri(gateway.ServerAddress!, "phone-match"));
        question.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        question.Content = JsonContent.Create(new PhoneQuestion(phoneNumber));
        try
        {
            using var response = await http.CreateClient(HttpClientFor(gateway.Id)).SendAsync(question, cancellationToken);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PhoneAnswer>(cancellationToken))?.Matches
                ?? throw new BankConnectionException(BankProblem.Refused, "It didn't say whether the phone number matches.");
        }
        catch (Exception error) when (error is HttpRequestException or JsonException)
        {
            throw new BankConnectionException(BankProblem.NoAnswer, "It didn't answer whether the phone number matches.", error);
        }
    }

    /// <summary>OpenIddict's own record of one exchange. It needs the request to know the browser by its cookie.</summary>
    private async Task<OpenIddictClientTransaction> TransactionForAsync(HttpContext browser)
    {
        var transaction = await transactions.CreateTransactionAsync();
        transaction.Properties[typeof(HttpRequest).FullName!] = new WeakReference<HttpRequest>(browser.Request);
        return transaction;
    }

    /// <summary>Lets OpenIddict do a step, and turns a refusal into one that Payzo understands.</summary>
    private async Task DispatchAsync<TContext>(TContext step)
        where TContext : BaseValidatingContext
    {
        await dispatcher.DispatchAsync(step);
        if (step.IsRejected)
        {
            throw Explain(step.Error, step.ErrorDescription);
        }
    }

    private static BankConnectionException Explain(string? error, string? detail) => new(
        error switch
        {
            Errors.AccessDenied => BankProblem.Cancelled,
            Errors.ServerError or Errors.TemporarilyUnavailable => BankProblem.NoAnswer,
            // Everything about the state or the cookie that doesn't fit, and a code that is too old or was used.
            Errors.InvalidRequest or Errors.InvalidToken or Errors.InvalidGrant or Errors.MissingToken
                or LinkBelongsToThisPerson.NotTheirs or LinkBelongsToThisPerson.UsedBefore => BankProblem.NotThisLink,
            _ => BankProblem.Refused,
        },
        $"{error}: {detail}");

    private sealed record PhoneQuestion([property: JsonPropertyName(Claims.PhoneNumber)] string PhoneNumber);

    private sealed record PhoneAnswer([property: JsonPropertyName("matches")] bool? Matches);
}
