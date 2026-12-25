using System.Globalization;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Wording;

/// <summary>What stands in a notification.</summary>
internal sealed record NotificationText(string Title, string Body);

/// <summary>
/// Everything that Payzo writes to people outside of the app. A notification stands on a locked screen, where others can read it: so
/// it has the amount and the other person's name, and never a balance, an account or the note, which somebody else wrote and could
/// abuse to speak in our name (docs/brand/new-look/build-the-mix.md). The words are those of the app: <c>outcome-words.ar.json</c>.
/// </summary>
/// <param name="isTestMoney">Then every message begins with that, where no phone cuts it off (TEST-3 in the threat model).</param>
internal abstract class Words(bool isTestMoney)
{
    public static Words In(string language, bool isTestMoney) => language == RequestLanguage.English ? new EnglishWords(isTestMoney) : new ArabicWords(isTestMoney);

    /// <summary>A language as browsers name it.</summary>
    public abstract string Language { get; }

    /// <summary>Which way it is read: <c>rtl</c> or <c>ltr</c>.</summary>
    public abstract string Direction { get; }

    /// <summary>The money is in the person's account.</summary>
    public abstract NotificationText Received(long amount, string from);

    /// <summary>It has left the payer's bank, and nobody has confirmed that it arrived. So this never says that it did.</summary>
    public abstract NotificationText OnItsWay(long amount, string from);

    /// <summary>It was on its way to the person, and went back to the payer.</summary>
    public abstract NotificationText NeverCame(long amount, string from);

    /// <summary>The person sent it, and it is in their account again.</summary>
    public abstract NotificationText CameBack(long amount, string to);

    protected abstract string TestMoney { get; }

    protected NotificationText Say(string title, string body) => new(isTestMoney ? $"{TestMoney}: {title}" : title, body);

    /// <summary>
    /// As the app writes it: 1,500 or 1,250.50, always from left to right. The digits are 123, also for people who chose the others
    /// in the app, because only their phone knows that.
    /// </summary>
    protected static string Number(long hundredths) =>
        $"\u2066{(hundredths % 100 == 0 ? (hundredths / 100).ToString("N0", CultureInfo.InvariantCulture) : (hundredths / 100m).ToString("N2", CultureInfo.InvariantCulture))}\u2069";

    /// <summary>A name can be in the other language. These invisible signs keep the words around it in their order.</summary>
    protected static string Name(string name) => $"\u2068{name}\u2069";
}

internal sealed class ArabicWords(bool isTestMoney) : Words(isTestMoney)
{
    public override string Language => RequestLanguage.Arabic;

    public override string Direction => "rtl";

    protected override string TestMoney => "أموال تجريبية";

    public override NotificationText Received(long amount, string from) => Say($"وصلتك {Lira(amount)}", $"من {Name(from)}. المال في حسابك.");

    public override NotificationText OnItsWay(long amount, string from) => Say($"{Lira(amount)} في الطريق إليك", $"من {Name(from)}. بنكك يضيفها الآن.");

    public override NotificationText NeverCame(long amount, string from) => Say($"لم تصلك {Lira(amount)}", $"عاد المال إلى {Name(from)}.");

    public override NotificationText CameBack(long amount, string to) => Say($"عادت إليك {Lira(amount)}", $"كانت إلى {Name(to)}. أعادها البنك الآخر، والمبلغ كله في حسابك من جديد.");

    /// <summary>After 3 to 10, and after 103 to 110 and so on, Arabic has the plural. A fraction takes the singular.</summary>
    private static string Lira(long hundredths) =>
        $"{Number(hundredths)} {(hundredths % 100 == 0 && hundredths / 100 % 100 is >= 3 and <= 10 ? "ليرات" : "ليرة")}";
}

internal sealed class EnglishWords(bool isTestMoney) : Words(isTestMoney)
{
    public override string Language => RequestLanguage.English;

    public override string Direction => "ltr";

    protected override string TestMoney => "Test money";

    public override NotificationText Received(long amount, string from) => Say($"You got {Lira(amount)}", $"From {Name(from)}. The money is in your account.");

    public override NotificationText OnItsWay(long amount, string from) => Say($"{Lira(amount)} on its way to you", $"From {Name(from)}. Your bank is adding it now.");

    public override NotificationText NeverCame(long amount, string from) => Say($"{Lira(amount)} didn’t reach you", $"The money went back to {Name(from)}.");

    public override NotificationText CameBack(long amount, string to) => Say($"{Lira(amount)} came back to you", $"It was for {Name(to)}. The other bank sent it back, and all of it is in your account again.");

    private static string Lira(long hundredths) => $"{Number(hundredths)} lira";
}
