using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankMessages;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using OpenIddict.Client.AspNetCore;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Operations;
using Polly;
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
    IHttpClientFactory http, IBankingKeys keys, PublishedKeys bankKeys, SignedMessages messages, TimeProvider time,
    ILogger<GatewayConnection> logger) : IBankConnection
{
    /// <summary>The permission to see the account and to read its balance.</summary>
    public const string AccountPermission = "account";

    /// <summary>The permission to send payments. Collecting a shop's fee is a third one, which only shops give.</summary>
    public const string PaymentsPermission = "payments";

    /// <summary>Says which bank of a network: in the request, in the state and in the answer.</summary>
    private const string BankName = "bank";

    public string Id => gateway.Id;

    public IReadOnlyList<Bank> Banks { get; } = [.. gateway.Banks.Select(bank => new Bank(bank.Id, bank.ArabicName, bank.EnglishName, bank.Abilities ?? []))];

    /// <summary>
    /// For everything that isn't part of OAuth: the client with Payzo's certificate. It repeats a request by itself only if
    /// that is marked as <see cref="SafeToRepeat"/>.
    /// </summary>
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
            throw new BankConnectionException(BankProblem.Unclear, "It said too little about the person, or named another bank than the one that was asked.");
        }

        bool? isAdult = bool.TryParse(person.GetClaim("age_over_18"), out var adult) ? adult : null;
        return new(bank, reference, name, isAdult, await PhoneMatchesAsync(token, phoneNumber, cancellationToken), number, access);
    }

    public async Task<long> ReadBalanceAsync(string access, string accountNumber, CancellationToken cancellationToken)
    {
        var token = await TokenForAsync(access, cancellationToken);
        var id = Guid.NewGuid().ToString("N"); // ISO has room for 35 characters
        try
        {
            var answer = await AskAsync(
                "balance", token, id, IsoMessages.BalanceQuestion, BalanceMessages.Ask(id, accountNumber, time.GetUtcNow()), IsoMessages.BalanceAnswer,
                cancellationToken);
            return BalanceMessages.Read(answer, id, accountNumber);
        }
        catch (BadMessageException error)
        {
            throw new BankConnectionException(BankProblem.Unclear, $"Its answer about a balance doesn't count. {error.Message}", error);
        }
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
            using var response = await http.CreateClient(HttpClientFor(gateway.Id)).SendAsync(question.MarkAsSafeToRepeat(), cancellationToken);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<PhoneAnswer>(cancellationToken))?.Matches
                ?? throw new BankConnectionException(BankProblem.Unclear, "It didn't say whether the phone number matches.");
        }
        catch (Exception error) when (error is HttpRequestException or ExecutionRejectedException or JsonException)
        {
            throw new BankConnectionException(BankProblem.NoAnswer, "It didn't answer whether the phone number matches.", error);
        }
    }

    /// <summary>What a link gives lasts long. Each time it is used, it is swapped for something that lasts for minutes.</summary>
    private async Task<string> TokenForAsync(string access, CancellationToken cancellationToken)
    {
        try
        {
            var token = await client.AuthenticateWithRefreshTokenAsync(new()
            {
                RegistrationId = gateway.Id,
                RefreshToken = access,
                DisableUserInfo = true, // who it is, we know already
                CancellationToken = cancellationToken,
            });
            return token.AccessToken;
        }
        catch (OpenIddictExceptions.ProtocolException error)
        {
            throw error.Error == Errors.InvalidGrant
                ? new BankConnectionException(BankProblem.LinkEnded, $"{error.Error}: {error.ErrorDescription}", error)
                : Explain(error.Error, error.ErrorDescription);
        }
    }

    /// <summary>Sends a signed question, and opens the signed answer to it. A question changes nothing, so it can be sent again.</summary>
    /// <returns>The ISO message in the answer.</returns>
    private async Task<string> AskAsync(
        string address, string token, string id, string questionKind, string question, string answerKind, CancellationToken cancellationToken)
    {
        var bank = gateway.Issuer!.AbsoluteUri;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(gateway.ServerAddress!, address));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(
            messages.Sign(new(questionKind, id, Sender: gateway.ClientId, Receiver: bank), question, keys.Messages), mediaType: new("application/jwt"));
        try
        {
            var bankClient = http.CreateClient(HttpClientFor(gateway.Id));
            using var response = await bankClient.SendAsync(request.MarkAsSafeToRepeat(), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new BankConnectionException(
                    response.StatusCode switch
                    {
                        HttpStatusCode.Forbidden => BankProblem.LinkEnded, // somebody ended it in the bank's own system
                        >= HttpStatusCode.InternalServerError => BankProblem.NoAnswer,
                        >= HttpStatusCode.BadRequest => BankProblem.Refused,
                        _ => BankProblem.Unclear,
                    },
                    $"It answered {(int)response.StatusCode} at {address}.");
            }

            var signed = await response.Content.ReadAsStringAsync(cancellationToken);
            var theirKeys = await bankKeys.OfAsync(new Uri(gateway.ServerAddress!, ".well-known/jwks"), SignedMessages.KeyIdOf(signed), bankClient, cancellationToken);
            return (await messages.OpenAnswerAsync(signed, id, answerKind, sender: bank, receiver: gateway.ClientId, theirKeys)).Text;
        }
        catch (Exception error) when (error is HttpRequestException or ExecutionRejectedException or UnreadableKeysException)
        {
            throw new BankConnectionException(BankProblem.NoAnswer, $"It didn't answer at {address}.", error);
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
