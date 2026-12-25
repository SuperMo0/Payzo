using System.Globalization;
using System.Text;

namespace Payzo.Server.Operations;

/// <summary>
/// Characters that nobody sees and that change how the rest of a line is read. Some turn text around, so that a name or a note could
/// look as if it were a part of the amount beside it. The marks that Arabic keyboards add (U+200E, U+200F and U+061C) are fine.
/// </summary>
internal static class HiddenCharacters
{
    public static bool IsOne(char letter) => TurnsText(letter) || BreaksLine(letter);

    /// <summary>
    /// For a text that nobody can be asked to correct, such as a name. It also takes out what has no width: two names could look the same
    /// with it, and be different. Words stay apart where a line was broken.
    /// </summary>
    public static string RemoveFrom(string text)
    {
        var seen = new StringBuilder(text.Length);
        foreach (var letter in text.EnumerateRunes())
        {
            if (!HasNoWidth(letter))
            {
                seen.Append(letter.IsBmp && BreaksLine((char)letter.Value) ? " " : letter.ToString());
            }
        }

        var rest = seen.ToString();
        // Most of them had nothing of all that, and stay exactly as they are.
        return rest == text ? text : string.Join(' ', rest.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool TurnsText(char letter) => letter is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    /// <summary>
    /// What Unicode calls "default ignorable" (DerivedCoreProperties.txt, version 18), and .NET has no name for. Those that turn text are
    /// among them. Some stay, because Arabic script needs them: U+200C and U+200D, which join and separate letters, and the marks above.
    /// </summary>
    private static bool HasNoWidth(Rune letter) => letter.Value is 0xAD or 0x34F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x200B
        or (>= 0x202A and <= 0x202E) or (>= 0x2060 and <= 0x206F) or 0x3164 or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF or 0xFFA0 or (>= 0xFFF0 and <= 0xFFF8)
        or (>= 0x1BCA0 and <= 0x1BCA3) or (>= 0x1D173 and <= 0x1D17A) or (>= 0xE0000 and <= 0xE0FFF);

    /// <summary>For a text in which there must be none, because what stands behind it could be taken for something else.</summary>
    public static bool BreaksLine(char letter) =>
        char.IsControl(letter) || char.GetUnicodeCategory(letter) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
