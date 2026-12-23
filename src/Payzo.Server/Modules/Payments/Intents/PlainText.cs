using System.ComponentModel.DataAnnotations;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments.Intents;

/// <summary>
/// Text that somebody writes for somebody else: one line, without <see cref="HiddenCharacters"/>. Whoever shows the text writes it as
/// text, never as HTML.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
internal sealed class PlainTextAttribute() : ValidationAttribute("Write one line of plain text.")
{
    public override bool IsValid(object? value) => value is not string text || !text.Any(HiddenCharacters.IsOne);
}
