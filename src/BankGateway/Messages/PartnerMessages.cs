using BankGateway.Settings;
using BankMessages;
using Microsoft.Extensions.Options;

namespace BankGateway.Messages;

/// <summary>
/// Takes signed questions from partners and gives signed answers. A partner has shown its certificate and a token before
/// anything comes here. The signature is a proof that stays: it says who asked what.
/// </summary>
internal sealed class PartnerMessages(
    SignedMessages messages, PublishedKeys partnerKeys, GatewayKeys keys, GivenAnswers answers, IHttpClientFactory http, IOptions<GatewaySettings> settings)
{
    /// <summary>The HTTP client that fetches the keys of partners.</summary>
    public const string KeysClient = "partner-keys";

    /// <param name="partner">Whose token came along. The message has to be signed by the same one.</param>
    /// <param name="about">What else has to be the same when the question comes again, such as the link that the token stands for.</param>
    /// <param name="jwt">What came.</param>
    /// <param name="questionKind">What it has to be, such as <see cref="IsoMessages.BalanceQuestion"/>.</param>
    /// <param name="answerKind">What goes back.</param>
    /// <param name="answer">Turns the question into the text of the answer.</param>
    /// <exception cref="BadMessageException">The question doesn't count, or makes no sense.</exception>
    /// <exception cref="UnreadableKeysException">The partner's keys can't be read.</exception>
    public async Task<string> AnswerAsync(
        PartnerSettings partner, string about, string jwt, string questionKind, string answerKind, Func<OpenedMessage, Task<string>> answer,
        CancellationToken cancellationToken)
    {
        var bank = settings.Value.PublicAddress!.AbsoluteUri;
        using var client = http.CreateClient(KeysClient);
        var theirKeys = await partnerKeys.OfAsync(partner.KeysAddress!, SignedMessages.KeyIdOf(jwt), client, cancellationToken);
        var question = await messages.OpenAsync(jwt, questionKind, sender: partner.Id, receiver: bank, theirKeys);
        return await answers.OnceAsync(
            partner.Id, question, about: $"{about}/{jwt}",
            async () => messages.Sign(
                new(answerKind, Guid.NewGuid().ToString("N"), Sender: bank, Receiver: partner.Id, AnswerTo: question.Id),
                await answer(question), keys.Signing[0]),
            cancellationToken);
    }
}
