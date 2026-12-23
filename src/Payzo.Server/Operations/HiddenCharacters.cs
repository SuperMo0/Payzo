using System.Globalization;

namespace Payzo.Server.Operations;

/// <summary>
/// Characters that nobody sees and that change how the rest of a line is read. Some turn text around, so that a name or a note could
/// look as if it were a part of the amount beside it. The marks that Arabic keyboards add (U+200E, U+200F and U+061C) are fine.
/// </summary>
internal static class HiddenCharacters
{
    public static bool IsOne(char letter) => TurnsText(letter) || BreaksLine(letter);

    /// <summary>For a text that nobody can be asked to correct. Words stay apart where a line was broken.</summary>
    public static string RemoveFrom(string text)
    {
        if (!text.Any(IsOne))
        {
            return text; // most of them, and exactly as they are
        }

        var seen = string.Concat(text.Where(letter => !TurnsText(letter)).Select(letter => BreaksLine(letter) ? ' ' : letter));
        return string.Join(' ', seen.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool TurnsText(char letter) => letter is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    private static bool BreaksLine(char letter) =>
        char.IsControl(letter) || char.GetUnicodeCategory(letter) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
