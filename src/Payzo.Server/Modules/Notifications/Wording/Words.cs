using System.Globalization;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Wording;

/// <summary>What stands in a notification.</summary>
internal sealed record NotificationText(string Title, string Body);

/// <summary>
/// Everything that Payzo writes to people outside of the app. A notification stands on a locked screen, where others can read it: so
/// it has the amount and the other person's name, and never a balance, an account or the note, which somebody else wrote and could
/// abuse to speak in our name (docs/brand/new-look/build-the-mix.md). The same holds for the subject of an email, and nobody's name
/// stands there either: it is a header. The words are those of the app: <c>outcome-words.ar.json</c>.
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

    /// <summary>
    /// It was on its way to the person, and went back to the payer. It can even have been in their account for a moment, so this never
    /// says that it didn't reach them (ADR 0005).
    /// </summary>
    public abstract NotificationText WentBack(long amount, string from);

    /// <summary>The person sent it, and it is in their account again.</summary>
    public abstract NotificationText CameBack(long amount, string to);

    /// <summary>
    /// What the person sent had arrived, and now a part or all of it is back. It says how much it was altogether: whoever was away may never have read that it
    /// had arrived. And it doesn't say who sent it back, because only the person's own bank has spoken, and the other person can have the same one.
    /// </summary>
    /// <param name="amount">What came back this time.</param>
    /// <param name="of">What the whole payment was about.</param>
    public abstract NotificationText PartCameBack(long amount, long of, string to);

    /// <summary>The same for whoever had got it: it left their account again. It never says why, because that could say something about the payer.</summary>
    /// <inheritdoc cref="PartCameBack" path="/param"/>
    public abstract NotificationText LeftAgain(long amount, long of, string from);

    /// <summary>What we are called.</summary>
    public abstract string Payzo { get; }

    /// <summary>The first email to an address. Whoever reads it may have never heard of us, because anybody can type any address.</summary>
    /// <param name="code">Six digits.</param>
    public abstract EmailText ConfirmAddress(string code);

    /// <summary>What the person paid is in the other one's account.</summary>
    public abstract EmailText ReceiptForPaying(ReceiptFacts facts);

    /// <summary>What somebody paid them is in their account.</summary>
    public abstract EmailText ReceiptForGetting(ReceiptFacts facts);

    /// <summary>What they paid is in their own account again. It was never completed, so nobody has a receipt for it.</summary>
    /// <param name="facts">With the whole payment as the amount.</param>
    /// <param name="isAccountNotUsable">Whether the bank gave that as the reason. Otherwise it gave none that helps.</param>
    public abstract EmailText ReceiptForComingBack(ReceiptFacts facts, bool isAccountNotUsable);

    /// <summary>What they paid had arrived, and a part or all of it came back later. Whoever has a receipt has to know that it isn't the whole truth any more.</summary>
    /// <param name="facts">With what came back this time as the amount.</param>
    /// <param name="of">What the whole payment was about.</param>
    /// <param name="isAccountNotUsable">As for one that came back whole.</param>
    public abstract EmailText ReceiptForPartBack(ReceiptFacts facts, long of, bool isAccountNotUsable);

    /// <summary>The same for whoever had got it. It names no reason, because that could say something about the payer.</summary>
    /// <inheritdoc cref="ReceiptForPartBack" path="/param[@name='facts' or @name='of']"/>
    public abstract EmailText ReceiptForLeavingAgain(ReceiptFacts facts, long of);

    protected abstract string TestMoney { get; }

    protected abstract string NotReal { get; }

    protected bool IsTestMoney => isTestMoney;

    protected NotificationText Say(string title, string body) => new(isTestMoney ? $"{TestMoney}: {title}" : title, body);

    /// <summary>The subject begins with "test money" too. Below it stands in a line of its own.</summary>
    protected EmailText Write(string title) => new(isTestMoney ? $"{TestMoney}: {title}" : title, title, isTestMoney ? NotReal : null);

    /// <summary>In groups of four, as the app writes it, so that people can compare it.</summary>
    protected static string InGroups(string number) => LeftToRight(string.Join(' ', number.Chunk(4).Select(group => new string(group))));

    /// <summary>
    /// As the app writes it: 1,500 or 1,250.50, always from left to right. The digits are 123, also for people who chose the others
    /// in the app, because only their phone knows that.
    /// </summary>
    protected static string Number(long hundredths) =>
        LeftToRight(hundredths % 100 == 0 ? (hundredths / 100).ToString("N0", CultureInfo.InvariantCulture) : (hundredths / 100m).ToString("N2", CultureInfo.InvariantCulture));

    /// <summary>For letters and digits that are read from left to right in every language.</summary>
    private static string LeftToRight(string text) => $"\u2066{text}\u2069";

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

    public override NotificationText WentBack(long amount, string from) => Say($"عادت إلى المرسل {Lira(amount)}", $"المال عند {Name(from)} من جديد.");

    public override NotificationText CameBack(long amount, string to) => Say(BackTo(amount), $"كنت قد أرسلتها إلى {Name(to)}. أعادها البنك الآخر، والمبلغ كله في حسابك من جديد.");

    public override NotificationText PartCameBack(long amount, long of, string to) => Say(BackTo(amount), BackFrom(amount, of, to));

    public override NotificationText LeftAgain(long amount, long of, string from) => Say(AwayFrom(amount), AwayTo(amount, of, from));

    public override string Payzo => "بايزو";

    protected override string NotReal => "أموال تجريبية، وليست أموالاً حقيقية";

    public override EmailText ConfirmAddress(string code) => new("رمز لتأكيد بريدك الإلكتروني", "أكّد بريدك الإلكتروني", Note: null)
    {
        Paragraphs = ["كتب أحدهم عنوان بريدك الإلكتروني هذا في بايزو ليتلقى عليه إيصالات الدفعات. إن كنت أنت من كتبه، فاكتب هذا الرمز في التطبيق:"],
        Code = code,
        AfterCode =
        [
            "يعمل الرمز لمدة 10 دقائق. إن وصلك أكثر من رمز، فالأحدث وحده يعمل. لا تعطه لأحد، حتى لو قال إنه من بايزو.",
            "إن لم تكن أنت، فتجاهل هذه الرسالة. من دون الرمز لا يصل أي إيصال إلى هذا العنوان.",
        ],
        Footer =
        [
            "بايزو تطبيق لإرسال المال واستلامه بالليرة عبر حسابك في البنك." + (IsTestMoney ? $" ما زال قيد التجربة، وكل ما فيه {TestMoney}." : ""),
        ],
    };

    public override EmailText ReceiptForPaying(ReceiptFacts facts) => Receipt(facts, $"وصلت الدفعة التي أرسلتها: {Lira(facts.Amount)}", $"المال عند {Name(facts.Person)}.", isIncoming: false);

    public override EmailText ReceiptForGetting(ReceiptFacts facts) => Receipt(facts, $"وصلتك {Lira(facts.Amount)}", "المال في حسابك.", isIncoming: true);

    public override EmailText ReceiptForComingBack(ReceiptFacts facts, bool isAccountNotUsable) =>
        WithReason(Receipt(facts, BackTo(facts.Amount), "المبلغ كله في حسابك من جديد.", isIncoming: false), isAccountNotUsable);

    public override EmailText ReceiptForPartBack(ReceiptFacts facts, long of, bool isAccountNotUsable) =>
        WithReason(Receipt(facts, BackTo(facts.Amount), BackFrom(facts.Amount, of, facts.Person), isIncoming: false, KeepWithReceipt), isAccountNotUsable);

    public override EmailText ReceiptForLeavingAgain(ReceiptFacts facts, long of) =>
        Receipt(facts, AwayFrom(facts.Amount), AwayTo(facts.Amount, of, facts.Person), isIncoming: true, KeepWithReceipt);

    private static EmailText WithReason(EmailText text, bool isAccountNotUsable) =>
        text with { Facts = [.. text.Facts, new("السبب", isAccountNotUsable ? "أحد الحسابين لا يقبل الدفعات الآن" : "لم يذكر البنك سبباً واضحاً")] };

    private const string KeepWithReceipt = "إن وصلك إيصال بهذه الدفعة، فاحتفظ بهذه الرسالة معه. الإيصال وحده لم يعد يقول كل شيء.";

    private static string BackTo(long amount) => $"عادت إليك {Lira(amount)}";

    private static string BackFrom(long amount, long of, string to) => amount == of
        ? $"كنت قد أرسلتها إلى {Name(to)}، والمبلغ كله في حسابك من جديد."
        : $"كنت قد أرسلت {Lira(of)} إلى {Name(to)}. هذا جزء منها، وهو في حسابك من جديد.";

    private static string AwayFrom(long amount) => $"عادت {Lira(amount)} من حسابك إلى المرسل";

    private static string AwayTo(long amount, long of, string from) => amount == of
        ? $"كانت قد وصلتك من {Name(from)}، وعاد المبلغ كله."
        : $"كانت قد وصلتك {Lira(of)} من {Name(from)}، وهذا جزء منها.";

    private EmailText Receipt(ReceiptFacts facts, string title, string where, bool isIncoming, params string[] more) => Write(title) with
    {
        Paragraphs = [where, .. more],
        Facts =
        [
            new(isIncoming ? "من" : "إلى", Name(facts.Person)),
            new("متى", Date(facts.At)),
            .. facts.BackAt is { } back ? (EmailFact[])[new("عادت", Date(back))] : [],
            new("رقم العملية", InGroups(facts.Number)),
        ],
        Link = new("افتحها في بايزو", facts.Page),
        Footer =
        [
            "تصلك الإيصالات لأنك أضفت هذا العنوان في بايزو. يمكنك إيقافها في التطبيق، من «ملفي».",
            "لا يطلب منك بايزو رقمك السري في رسالة أبداً.",
        ],
    };

    /// <summary>With the names of the months that people in Syria use, as in the app.</summary>
    private static string Date(DateTime at) => string.Create(CultureInfo.InvariantCulture, $"{at.Day} {Months[at.Month - 1]} {at.Year}، {at:HH:mm}");

    private static readonly string[] Months =
        ["كانون الثاني", "شباط", "آذار", "نيسان", "أيار", "حزيران", "تموز", "آب", "أيلول", "تشرين الأول", "تشرين الثاني", "كانون الأول"];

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

    public override NotificationText WentBack(long amount, string from) => Say($"{Lira(amount)} went back to the sender", $"{Name(from)} has the money again.");

    public override NotificationText CameBack(long amount, string to) => PartCameBack(amount, amount, to);

    public override NotificationText PartCameBack(long amount, long of, string to) => Say(BackTo(amount), BackFrom(amount, of, to));

    public override NotificationText LeftAgain(long amount, long of, string from) => Say(AwayFrom(amount), AwayTo(amount, of, from));

    public override string Payzo => "Payzo";

    protected override string NotReal => "Test money, not real money";

    public override EmailText ConfirmAddress(string code) => new("A code to confirm your email address", "Confirm your email address", Note: null)
    {
        Paragraphs = ["Somebody typed this address into Payzo, to get receipts for payments here. If it was you, type this code in the app:"],
        Code = code,
        AfterCode =
        [
            "It works for 10 minutes. If you got several, only the newest one works. Never give it to anyone, even if they say they’re from Payzo.",
            "If it wasn’t you, ignore this email. Without the code, no receipts go to this address.",
        ],
        Footer =
        [
            "Payzo is an app for sending and receiving lira with your own bank account." + (IsTestMoney ? " It’s still being tried out, with test money only." : ""),
        ],
    };

    public override EmailText ReceiptForPaying(ReceiptFacts facts) => Receipt(facts, $"Your payment of {Lira(facts.Amount)} arrived", $"{Name(facts.Person)} has the money.", isIncoming: false);

    public override EmailText ReceiptForGetting(ReceiptFacts facts) => Receipt(facts, $"You got {Lira(facts.Amount)}", "The money is in your account.", isIncoming: true);

    public override EmailText ReceiptForComingBack(ReceiptFacts facts, bool isAccountNotUsable) =>
        WithReason(Receipt(facts, BackTo(facts.Amount), "All of it is in your account again.", isIncoming: false), isAccountNotUsable);

    public override EmailText ReceiptForPartBack(ReceiptFacts facts, long of, bool isAccountNotUsable) =>
        WithReason(Receipt(facts, BackTo(facts.Amount), BackFrom(facts.Amount, of, facts.Person), isIncoming: false, KeepWithReceipt), isAccountNotUsable);

    public override EmailText ReceiptForLeavingAgain(ReceiptFacts facts, long of) =>
        Receipt(facts, AwayFrom(facts.Amount), AwayTo(facts.Amount, of, facts.Person), isIncoming: true, KeepWithReceipt);

    private static EmailText WithReason(EmailText text, bool isAccountNotUsable) =>
        text with { Facts = [.. text.Facts, new("Why", isAccountNotUsable ? "One of the two accounts can’t take payments now" : "The bank didn’t give a clear reason")] };

    private const string KeepWithReceipt = "If you got a receipt for this payment, keep this email with it. The receipt alone no longer tells the whole story.";

    private static string BackTo(long amount) => $"{Lira(amount)} came back to you";

    private static string BackFrom(long amount, long of, string to) => amount == of
        ? $"You had sent it to {Name(to)}. All of it is in your account again."
        : $"You had sent {Lira(of)} to {Name(to)}. This is a part of it, and it is in your account again.";

    private static string AwayFrom(long amount) => $"{Lira(amount)} left your account again";

    private static string AwayTo(long amount, long of, string from) => amount == of
        ? $"You had got it from {Name(from)}. All of it went back to the sender."
        : $"You had got {Lira(of)} from {Name(from)}. This part of it went back to the sender.";

    private EmailText Receipt(ReceiptFacts facts, string title, string where, bool isIncoming, params string[] more) => Write(title) with
    {
        Paragraphs = [where, .. more],
        Facts =
        [
            new(isIncoming ? "From" : "To", Name(facts.Person)),
            new("When", Date(facts.At)),
            .. facts.BackAt is { } back ? (EmailFact[])[new(isIncoming ? "It left again" : "It came back", Date(back))] : [],
            new("Payment no.", InGroups(facts.Number)),
        ],
        Link = new("Open it in Payzo", facts.Page),
        Footer =
        [
            "You get receipts because you added this address in Payzo. You can switch them off in the app, under Me.",
            "Payzo never asks for your PIN in an email.",
        ],
    };

    private static string Date(DateTime at) => at.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    private static string Lira(long hundredths) => $"{Number(hundredths)} lira";
}
