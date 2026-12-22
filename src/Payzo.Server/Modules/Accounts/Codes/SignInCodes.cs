using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>Why nothing was sent.</summary>
/// <param name="Reason">What stopped it.</param>
/// <param name="Wait">How long until it is worth asking again, if that is known.</param>
internal sealed record NoCode(CodeRefusal Reason, TimeSpan? Wait = null);

/// <summary>A code that is on its way.</summary>
/// <param name="Id">The message. It is also the receipt for what it was counted in for the number.</param>
/// <param name="Code">Six digits.</param>
/// <param name="Channel">How it was sent.</param>
/// <param name="Group">Whose wrong guesses count together (<see cref="CodeGuesses"/>).</param>
/// <param name="Tries">How many tries it allows: five, or what is left of those for all codes of the group.</param>
internal sealed record SentCode(Guid Id, string Code, CodeChannel Channel, string Group, int Tries);

/// <summary>
/// Makes codes and sends them, as long as no limit says otherwise. docs/adr/0009-codes-and-abuse.md explains the limits.
/// None of them depends on whether the number has an account.
/// </summary>
internal sealed class SignInCodes(
    RateLimits limits, CodeGuesses guesses, Phones phones, Devices devices, ReceivedCodes received,
    IEnumerable<ICodeSender> senders, CodeBudget budget, SentMessages messages, IOptions<SignInOptions> options, CodeLog log)
{
    /// <summary>For one code (<c>docs/spec.md</c>).</summary>
    private const int MostTries = 5;

    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>The ways in which a code can come, the first choice first.</summary>
    public CodeChannel[] Channels => [.. senders.Select(sender => sender.Channel)];

    /// <summary>Sends a new code. One that couldn't be sent doesn't count.</summary>
    /// <param name="phone">Where to.</param>
    /// <param name="context">The request, which says who asks.</param>
    /// <param name="receivedCode">
    /// A code that went to this number before, from somebody who met the number's limit. It shows that they hold the phone.
    /// </param>
    public async Task<(SentCode? Sent, NoCode? Refused)> SendAsync(PhoneNumber phone, HttpContext context, string? receivedCode)
    {
        var device = Devices.Of(context);
        var isKnown = devices.Knows(device, phone);
        var number = phones.Lookup(phone);
        // What strangers do with a number doesn't count for a phone that has proven it, nor the other way round.
        var group = isKnown ? $"{number}/{device.Id}" : number;

        // Somebody can fill the limit of an address that they share with a whole city. Whoever holds the phone gets past it.
        var holdsPhone = receivedCode is not null && await received.TakeAsync(phone, receivedCode);

        var here = await limits.TakeAllAsync(OfPhone(device, isKnown || holdsPhone ? null : devices.NetworkOf(context)));
        if (Full(here) is { } fromHere)
        {
            await KeepReceivedAsync();
            return Refuse(CodeRefusal.TooManyFromHere, fromHere.EndsIn);
        }

        RateLimit[] forNumber = [];
        var tries = MostTries;
        if (receivedCode is not null)
        {
            if (!holdsPhone)
            {
                return Refuse(CodeRefusal.WrongReceivedCode); // it still counts for this phone and its network
            }

            // Whoever holds the phone starts again, with tries that nobody else can use up.
            group = $"{number}/{Guid.CreateVersion7():N}";
        }
        else
        {
            var left = await guesses.LookAsync(group);
            var noTries = left.FirstOrDefault(limit => !limit.IsAllowed);
            forNumber = noTries is null
                ? await limits.TakeAllAsync(
                    new($"codes/{group}", options.Value.CodesPerDay, Day), new($"codes/{group}", options.Value.CodesPerHour, Hour))
                : [];
            if ((noTries ?? Full(forNumber)) is { } full)
            {
                await limits.GiveBackAsync(here);
                return Refuse(noTries is null ? CodeRefusal.TooManyForNumber : CodeRefusal.TooManyWrongCodes, full.EndsIn);
            }

            tries = (int)Math.Min(MostTries, left.Min(limit => limit.Left));
        }

        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var (sent, refused) = await HandOverAsync(
            phone, code, isKnown ? number : null, giveBack: () => limits.GiveBackAsync([.. here, .. forNumber]));
        if (sent is not { } message)
        {
            await limits.GiveBackAsync(forNumber);
            await KeepReceivedAsync();

            // Asking about many numbers without Telegram still counts for this phone, because each answer tells a stranger something.
            if (refused!.Reason != CodeRefusal.Unreachable)
            {
                await limits.GiveBackAsync(here);
            }

            log.Refused(refused.Reason);
            return (null, refused);
        }

        await limits.KeepReceiptAsync(message.Id, forNumber);
        await received.AddAsync(phone, code, message.Id);
        return (new(message.Id, code, message.Channel, group, tries), null);

        // It brought nothing, so it still counts.
        Task KeepReceivedAsync() => holdsPhone ? received.PutBackAsync(phone, receivedCode!) : Task.CompletedTask;
    }

    /// <summary>Tries one way after the other. The first that works is used.</summary>
    private async Task<((Guid Id, CodeChannel Channel)? Sent, NoCode? Refused)> HandOverAsync(
        PhoneNumber phone, string code, string? knownNumber, Func<Task> giveBack)
    {
        var reason = CodeRefusal.Unreachable;
        foreach (var sender in senders)
        {
            var payment = await budget.TakeAsync(sender.PriceUsd, knownNumber);
            if (!payment.Money.IsAllowed)
            {
                return (null, new(CodeRefusal.Paused, payment.Money.EndsIn));
            }

            Guid id;
            Delivery delivery;
            try
            {
                id = await messages.StartAsync(sender, phone);
                delivery = await sender.SendAsync(new(id, phone, code));
            }
            catch
            {
                await budget.SettleAsync(payment, costUsd: 0, wasSent: false);
                await giveBack();
                throw;
            }

            await budget.SettleAsync(payment, delivery.CostUsd, wasSent: delivery.Result == CodeResult.Sent);
            await messages.FinishAsync(id, delivery);
            log.Finished(sender.Channel, delivery);
            switch (delivery.Result)
            {
                case CodeResult.Sent:
                    return ((id, sender.Channel), null);
                case CodeResult.Failed:
                    reason = CodeRefusal.NotSent;
                    break;
            }
        }

        return (null, new(reason));
    }

    private Quota[] OfPhone(Device device, string? network) =>
    [
        new($"codes-of-device/{device.Id}", options.Value.CodesPerDeviceADay, Day),
        new($"codes-of-device/{device.Id}", options.Value.CodesPerDeviceAnHour, Hour),
        .. network is null ? (Quota[])[] : [new($"codes-of-network/{network}", options.Value.CodesPerNetworkAnHour, Hour)],
    ];

    private static RateLimit? Full(RateLimit[] limits) => limits is [{ IsAllowed: false } full] ? full : null;

    private (SentCode?, NoCode?) Refuse(CodeRefusal reason, TimeSpan? wait = null)
    {
        log.Refused(reason);
        return (null, new(reason, wait));
    }
}
