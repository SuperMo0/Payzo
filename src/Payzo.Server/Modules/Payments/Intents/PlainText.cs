using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Payzo.Server.Modules.Payments.Intents;

/// <summary>
/// Text that somebody writes for somebody else: one line, without characters that nobody sees and that change how the rest is
/// read. Some of those turn text around, so that a note could look as if it were a part of the amount beside it. The marks
/// that Arabic keyboards add (U+200E, U+200F and U+061C) are fine. Whoever shows the text writes it as text, never as HTML.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
internal sealed class PlainTextAttribute() : ValidationAttribute("Write one line of plain text.")
{
    public override bool IsValid(object? value) => value is not string text || !text.Any(IsHidden);

    private static bool IsHidden(char letter) =>
        char.IsControl(letter)
        || char.GetUnicodeCategory(letter) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        || letter is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';
}
