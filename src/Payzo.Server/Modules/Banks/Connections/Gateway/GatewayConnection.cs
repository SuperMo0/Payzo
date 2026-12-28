using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankMessages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using OpenIddict.Client.AspNetCore;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Keeping;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Modules.Payments.Contracts;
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
internal sealed partial class GatewayConnection(
    GatewaySettings gateway, IOpenIddictClientFactory transactions, IOpenIddictClientDispatcher dispatcher, OpenIddictClientService client,
    IHttpClientFactory http, IBankingKeys keys, PublishedKeys bankKeys, [FromKeyedServices(GatewayConnection.AtTheDoor)] PublishedKeys keysAtTheDoor, SeenKeys seenKeys, SignedMessages messages, KeptMessages kept, IToldPayments payments,
    RateLimits limits, IOptions<BanksSettings> settings, TimeProvider time, ILogger<GatewayConnection> logger) : IBankConnection
{
    /// <summary>The permission to see the account and to read its balance.</summary>
    public const string AccountPermission = "account";

    /// <summary>The permission to send payments. Collecting a shop's fee is a third one, which only shops give.</summary>
    public const string PaymentsPermission = "payments";

    /// <summary>
    /// The permission to ask how our payments stand. Payzo has it from the bank and not from a person, in a token of its own.
    /// </summary>
    private const string PaymentStatusPermission = "payment-status";

    /// <summary>Says which bank of a network: in the request, in the state and in the answer.</summary>
    private const string BankName = "bank";

    public string Id => gateway.Id;

    /// <summary>What the gateway calls itself on its messages.</summary>
    private string Issuer => gateway.Issuer!.AbsoluteUri;

    /// <summary>Where it publishes the keys that check its signatures. An address in a message is never followed.</summary>
    private Uri KeysAddress => new(gateway.ServerAddress!, ".well-known/jwks");

    public IReadOnlyList<Bank> Banks { get; } = [.. gateway.Banks.Select(bank => new Bank(bank.Id, bank.ArabicName, bank.EnglishName, bank.Abilities ?? []))];

    public PaymentTimes Times => gateway.Times;

    public bool IsFitForPayments { get; } = gateway.KeepsRules.Missing() is [];

    /// <summary>
    /// For everything that isn't part of OAuth: the client with Payzo's certificate. It repeats a request by itself only if
    /// that is marked as <see cref="SafeToRepeat"/>.
    /// </summary>
    public static string HttpClientFor(string gateway) => $"bank-gateway:{gateway}";

    /// <summary>
    /// Says which bank of the gateway a request is for. Each has a circuit breaker of its own, so one that doesn't answer doesn't
    /// stop the requests to all others.
    /// </summary>
    private static readonly HttpRequestOptionsKey<string> ForBank = new("payzo.bank");

    /// <returns>The bank that a request is for. Empty for the gateway itself, such as its keys.</returns>
    public static string BankOf(HttpRequestMessage request) => request.Options.TryGetValue(ForBank, out var bank) ? bank : "";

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

    public async Task<LinkedAtBank> FinishLinkAsync(
        LinkReturn answer, string phoneNumber, HttpContext browser, Func<Bank, string, Task> onPermission, CancellationToken cancellationToken)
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
        }
        finally
        {
            // From here on the bank has noted that the person has agreed, also if something about its answer doesn't fit. Any
            // bank of this connection does for giving it back.
            if (link.TokenResponse?.RefreshToken is { } access)
            {
                await onPermission(FindAsked(link) ?? Banks[0], access);
            }
        }

        return await ReadPersonAsync(link, phoneNumber, cancellationToken);
    }

    /// <summary>The bank that the person chose when the link began.</summary>
    private Bank? FindAsked(ProcessAuthenticationContext link) => Banks.SingleOrDefault(bank => bank.Id == link.Properties.GetValueOrDefault(BankName));

    private async Task<LinkedAtBank> ReadPersonAsync(ProcessAuthenticationContext link, string phoneNumber, CancellationToken cancellationToken)
    {
        var person = link.MergedPrincipal!;
        // A bank's system can have anything in a name, and the person can't correct it there. So what nobody sees is taken out, and the
        // account is linked all the same. From here on, everybody has only this name: the payer, the receipt, and whoever looks once
        // more before a payment is saved.
        var name = HiddenCharacters.RemoveFrom(person.GetClaim(Claims.Name) ?? "");
        if (link is not { BackchannelAccessToken: { } token, RefreshToken: { } access }
            || FindAsked(link) is not { } bank
            || person.GetClaim(BankName) != bank.Id
            || person.GetClaim(Claims.Subject) is not { Length: > 0 and <= 255 } reference
            || name is not { Length: > 0 and <= 140 }
            || person.GetClaim("account_number") is not { Length: > 0 and <= 34 } number)
        {
            throw new BankConnectionException(BankProblem.Unclear, "It said too little about the person, or named another bank than the one that was asked.");
        }

        bool? isAdult = bool.TryParse(person.GetClaim("age_over_18"), out var adult) ? adult : null;
        return new(bank, reference, name, isAdult, await PhoneMatchesAsync(bank.Id, token, phoneNumber, cancellationToken), number, access);
    }

    public async Task<long> ReadBalanceAsync(string access, AccountAtBank account, CancellationToken cancellationToken)
    {
        var token = await TokenForAsync(access, cancellationToken);
        var id = Guid.NewGuid().ToString("N"); // ISO has room for 35 characters
        try
        {
            // Neither the question nor the answer is kept: a balance is shown and forgotten.
            var question = Sign(IsoMessages.BalanceQuestion, id, BalanceMessages.Ask(id, account.Number, time.GetUtcNow()));
            var answer = await AskAsync(question, account.Bank, "balance", token, IsoMessages.BalanceAnswer, cancellationToken);
            return BalanceMessages.Read(answer.Text, id, account.Number);
        }
        catch (BadMessageException error)
        {
            throw new BankConnectionException(BankProblem.Unclear, $"Its answer about a balance doesn't count. {error.Message}", error);
        }
    }

    public async Task<bool> SendPaymentAsync(PaymentOrder payment, string access, Func<CancellationToken, Task<bool>> goesOut, CancellationToken cancellationToken)
    {
        var (id, isOnItsWay) = (Guid.NewGuid().ToString("N"), false);
        try
        {
            var token = await TokenForAsync(access, cancellationToken);
            if (!await goesOut(cancellationToken))
            {
                return false;
            }

            // However long this server stood still since somebody looked at the clock, for example because its machine was moved:
            // the instruction runs out when the last one may. After that, Payzo believes "I don't know it" (ADR 0005).
            var lastMoment = payment.ApprovedAt + Times.SendFor + SignedMessages.CountsFor;
            if (time.GetUtcNow() >= lastMoment)
            {
                throw new BankConnectionException(BankProblem.NoAnswer, "It was too late to send it.");
            }

            // Kept before it goes out, so that money never moves without a trace. If this fails, nothing is sent.
            var order = Sign(IsoMessages.PaymentOrder, id, PaymentMessages.WriteOrder(id, payment, time.GetUtcNow()), lastMoment);
            await KeepAsync(order, payment.Id, cancellationToken);
            isOnItsWay = true;
            PaymentSent(payment.Id, payment.From.Bank);
            // Not marked as safe to repeat, although it is: how often it is sent, and until when, decides whoever takes care
            // of the payment.
            _ = await AskAboutPaymentAsync(
                payment.Id, order, payment.From.Bank, "payments", token, IsoMessages.PaymentStatus, answer => PaymentMessages.ReadStatus(answer, payment),
                cancellationToken, isSafeToRepeat: false);
            // The bank has it, and has said so. That ends nothing, so it makes no difference whether the answer itself counts.
            return true;
        }
        catch (Exception error) when (AboutPayment(error, isOnItsWay) is { } problem)
        {
            throw problem;
        }
    }

    public async Task<BankReply> AskPaymentAsync(PaymentOrder payment, PaymentSide side, CancellationToken cancellationToken)
    {
        var account = side == PaymentSide.Payer ? payment.From : payment.To;
        try
        {
            var token = await OwnTokenAsync(cancellationToken);
            var question = Sign(
                PaymentQuestion.Kind, Guid.NewGuid().ToString("N"), new PaymentQuestion(account.Bank, PaymentMessages.ReferenceOf(payment), payment.Uetr).Write());
            await KeepAsync(question, payment.Id, cancellationToken);
            PaymentAsked(payment.Id, account.Bank);
            var (said, counts) = await AskAboutPaymentAsync(payment.Id, question, account.Bank, "payment-status", token, PaymentAnswer.Kind, Read, cancellationToken);
            return counts ? new(said) : new(Answer: null, HasItAllTheSame: said.IsKnown);
        }
        catch (Exception error) when (AboutPayment(error, isOnItsWay: true) is { } problem)
        {
            throw problem;
        }

        PaymentAtBank Read(string text)
        {
            var answer = PaymentAnswer.Read(text);
            if (!answer.IsKnown)
            {
                return PaymentAtBank.NotKnown;
            }

            var lines = PaymentMessages.ReadLines(answer.Lines!, payment, account);
            if (side == PaymentSide.Recipient)
            {
                return new(IsKnown: true, BankSays.NotDone, WhyRefused.Other, Code: null, lines);
            }

            var (code, reasons) = PaymentMessages.ReadStatus(
                answer.Status ?? throw new BadMessageException("It doesn't say how the payment stands."), payment);
            // This gateway hears from all of its banks. About any other it can only say that the money has left.
            var says = PaymentCodes.Read(code, reasons, canKnowOfArrival: Banks.Any(bank => bank.Id == payment.To.Bank));
            return new(IsKnown: true, says, PaymentCodes.WhyOf(reasons), string.Join(' ', [code, .. reasons]), lines);
        }
    }

    /// <summary>
    /// Where money moves, no HTTP status is a refusal: whatever answered may not have been the bank, or may have failed after
    /// the bank had begun. That goes for 403 too: something in between can send one after the bank has done its work.
    /// </summary>
    /// <param name="isOnItsWay">Whether a message about the payment can have reached the bank by then.</param>
    private static BankConnectionException? AboutPayment(Exception error, bool isOnItsWay) => error switch
    {
        BadMessageException => new(BankProblem.Unclear, $"Its answer about a payment doesn't count. {error.Message}", error),
        AnswerDoesNotFitException => new(BankProblem.DoesNotFit, error.Message, error),
        BankConnectionException { Problem: BankProblem.Refused } => new(BankProblem.Unclear, error.Message, error),
        BankConnectionException { Problem: BankProblem.LinkEnded } when isOnItsWay => new(BankProblem.Unclear, error.Message, error, saysForbidden: true),
        _ => null,
    };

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

    private async Task<bool> PhoneMatchesAsync(string bank, string token, string phoneNumber, CancellationToken cancellationToken)
    {
        using var question = new HttpRequestMessage(HttpMethod.Post, new Uri(gateway.ServerAddress!, "phone-match"));
        question.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        question.Content = JsonContent.Create(new PhoneQuestion(phoneNumber));
        question.Options.Set(ForBank, bank);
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

    /// <summary>
    /// A token that Payzo gets for itself, with its certificate (RFC 6749, 4.4). It opens nothing but
    /// <see cref="AskPaymentAsync"/>.
    /// </summary>
    private async Task<string> OwnTokenAsync(CancellationToken cancellationToken)
    {
        try
        {
            var token = await client.AuthenticateWithClientCredentialsAsync(new()
            {
                RegistrationId = gateway.Id,
                Scopes = [PaymentStatusPermission],
                CancellationToken = cancellationToken,
            });
            return token.AccessToken;
        }
        catch (OpenIddictExceptions.ProtocolException error)
        {
            throw new BankConnectionException(
                error.Error is Errors.ServerError or Errors.TemporarilyUnavailable ? BankProblem.NoAnswer : BankProblem.Unclear,
                $"It gave no token for asking about a payment. {error.Error}: {error.ErrorDescription}", error);
        }
    }

    /// <summary>A message of ours, ready to go.</summary>
    /// <param name="Jwt">All of it, signed.</param>
    private sealed record OurMessage(Envelope Envelope, string Text, string Jwt);

    /// <param name="notAfter">When it must not count any more, if that is earlier than usual.</param>
    private OurMessage Sign(string kind, string id, string text, DateTimeOffset? notAfter = null)
    {
        var envelope = new Envelope(kind, id, Sender: gateway.ClientId, Receiver: Issuer);
        return new(envelope, text, messages.Sign(envelope, text, keys.Messages, notAfter));
    }

    /// <summary>Keeps a message of ours about a payment. If this throws, it must not go out.</summary>
    private async Task KeepAsync(OurMessage message, Guid payment, CancellationToken cancellationToken)
    {
        try
        {
            if (!await kept.KeepAsync(new(gateway.Id, message.Envelope, message.Text, message.Jwt, keys.Messages, payment, IsOurs: true), cancellationToken))
            {
                throw new InvalidOperationException("A new message has the number of an earlier one.");
            }
        }
        catch (OperationCanceledException error)
        {
            // This was time for the bank, and our own database has used it up. The log must not say that the bank was silent.
            NotKept(message.Envelope.Kind, payment, error);
            throw new BankConnectionException(BankProblem.NoAnswer, "It got nothing from us, because our message couldn't be kept in time.", error);
        }
        catch (Exception error)
        {
            NotKept(message.Envelope.Kind, payment, error);
            throw;
        }
    }

    /// <summary>
    /// Sends a message about a payment, and reads the answer. That is kept before anybody believes it, so that a payment never ends
    /// without the proof of why (docs/adr/0010-kept-messages.md).
    /// </summary>
    /// <param name="read">Says what the text of the answer means, or throws if it doesn't fit the payment.</param>
    /// <returns>
    /// What the bank said, and whether that counts. It doesn't if it couldn't be kept, or if its time is wrong. Then it shows that the bank has
    /// the payment, if it says so, and nothing else: it ends nothing, and "I don't know it" is no answer.
    /// </returns>
    /// <inheritdoc cref="AskAsync" />
    private async Task<(T Said, bool Counts)> AskAboutPaymentAsync<T>(
        Guid payment, OurMessage question, string bank, string address, string token, string answerKind, Func<string, T> read,
        CancellationToken cancellationToken, bool isSafeToRepeat = true)
    {
        OpenedMessage answer;
        try
        {
            answer = await AskAsync(question, bank, address, token, answerKind, cancellationToken, isSafeToRepeat);
        }
        catch (UncountedMessageException error) when (error.Why == WhyUncounted.WrongTime)
        {
            await KeepAnswerAsync(error.Opened, MessageReport.WrongTime);
            WrongTime(answerKind, payment, bank);
            // The number of our question is random, and the bank names it. So it wrote this after we had asked, whatever its clock says.
            return (read(error.Opened.Text), Counts: false);
        }
        catch (UncountedMessageException error)
        {
            await KeepAnswerAsync(error.Opened, MessageReport.AnotherQuestion);
            throw;
        }

        T said;
        try
        {
            said = read(answer.Text);
        }
        catch (Exception error)
        {
            await KeepAnswerAsync(answer, error is AnswerDoesNotFitException ? MessageReport.DoesNotFit : MessageReport.Unreadable);
            throw;
        }

        return (said, Counts: await KeepAnswerAsync(answer, report: null));

        // False if it couldn't be kept, for whatever reason, also because the server is being stopped. This never throws: what the bank said must
        // not get lost with the proof of it.
        async Task<bool> KeepAnswerAsync(OpenedMessage message, MessageReport? report)
        {
            try
            {
                return await kept.KeepAsync(
                    new(gateway.Id, new(answerKind, message.Id, Sender: Issuer, Receiver: gateway.ClientId, message.AnswerTo), message.Text, message.Jwt, message.CheckedWith, payment, report),
                    cancellationToken);
            }
            catch (Exception error)
            {
                NotKept(answerKind, payment, error);
                return false;
            }
        }
    }

    /// <summary>Sends a signed message, and opens the signed answer to it.</summary>
    /// <param name="bank">Which bank of the gateway it is for.</param>
    /// <param name="isSafeToRepeat">True for a question: it changes nothing, so it can be sent again by itself.</param>
    private async Task<OpenedMessage> AskAsync(
        OurMessage question, string bank, string address, string token, string answerKind, CancellationToken cancellationToken, bool isSafeToRepeat = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(gateway.ServerAddress!, address));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(question.Jwt, mediaType: new("application/jwt"));
        request.Options.Set(ForBank, bank);
        try
        {
            var bankClient = http.CreateClient(HttpClientFor(gateway.Id));
            using var response = await bankClient.SendAsync(isSafeToRepeat ? request.MarkAsSafeToRepeat() : request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new BankConnectionException(
                    response.StatusCode switch
                    {
                        HttpStatusCode.Forbidden => BankProblem.LinkEnded, // somebody ended it in the bank's own system
                        // Something on the way gave up waiting, or wants us to slow down. That says nothing about the bank.
                        HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests => BankProblem.NoAnswer,
                        >= HttpStatusCode.InternalServerError => BankProblem.NoAnswer,
                        >= HttpStatusCode.BadRequest => BankProblem.Refused,
                        _ => BankProblem.Unclear,
                    },
                    $"It answered {(int)response.StatusCode} at {address}.");
            }

            var signed = await response.Content.ReadAsStringAsync(cancellationToken);
            var theirKeys = await bankKeys.OfAsync(KeysAddress, SignedMessages.KeyIdOf(signed), bankClient, cancellationToken);
            var answer = await messages.OpenAnswerAsync(signed, question.Envelope.Id, answerKind, sender: Issuer, receiver: gateway.ClientId, theirKeys);
            await seenKeys.NoteAsync(gateway.Id, theirKeys, cancellationToken); // it throws nothing, so the answer can't get lost here
            return answer;
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new BankConnectionException(BankProblem.Unclear, $"It answered with more than anybody reads at {address}.", error);
        }
        catch (Exception error) when (error is HttpRequestException or ExecutionRejectedException or UnreadableKeysException)
        {
            throw new BankConnectionException(BankProblem.NoAnswer, $"It didn't answer at {address}.", error);
        }
    }

    [LoggerMessage(LogLevel.Information, "Payment {PaymentId} goes to {Bank}, with the token of the payer.")]
    private partial void PaymentSent(Guid paymentId, string bank);

    [LoggerMessage(LogLevel.Information, "{Bank} is asked about payment {PaymentId}, with Payzo's own token.")]
    private partial void PaymentAsked(Guid paymentId, string bank);

    [LoggerMessage(LogLevel.Error, "A {Kind} about payment {PaymentId} couldn't be kept.")]
    private partial void NotKept(string kind, Guid paymentId, Exception error);

    [LoggerMessage(LogLevel.Warning, "The time on a {Kind} about payment {PaymentId} from {Bank} is wrong, so it ends nothing. Is the clock of the bank right, and ours?")]
    private partial void WrongTime(string kind, Guid paymentId, string bank);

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
