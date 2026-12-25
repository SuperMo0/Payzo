using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;
using Payzo.Server.Modules.Notifications.Wording;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// Makes an email out of words, as RFC 5322 and MIME want it: the plain text, and beside it the same as HTML. MimeKit writes the headers. The
/// HTML brings nothing along: no pictures, no scripts and no way to see who has opened it. Styles stand at each element, because Gmail and
/// others throw away the rest.
/// </summary>
internal sealed class EmailWriter(IOptions<EmailServer> server, TimeProvider time)
{
    /// <summary>Everything that isn't a letter becomes a sign that a browser only shows. Without this, Arabic letters would too, and take six times as long.</summary>
    private static readonly HtmlEncoder Escape = HtmlEncoder.Create(UnicodeRanges.All);

    private const string Ink = "#141b4d";
    private const string Quiet = "#3a4585";
    private const string Paper = "#d3deff";
    private const string Surface = "#eff3ff";
    private const string Raised = "#dce5ff";
    private const string Orange = "#f26a21";

    /// <param name="to">The address, and never a name beside it.</param>
    /// <param name="name">What it is called. An email that goes out twice has the same one both times, and many mailboxes then show it once.</param>
    /// <param name="text">What stands in it. Only a name in it can be from somebody else, and never in the subject.</param>
    /// <param name="words">In which language.</param>
    public MimeMessage Write(string to, string name, EmailText text, Words words)
    {
        var from = server.Value.From;
        var email = new MimeMessage { Date = time.GetUtcNow(), MessageId = $"{name}@{EmailAddress.DomainOf(from)}", Subject = text.Subject };
        email.From.Add(new MailboxAddress(words.Payzo, from));
        email.To.Add(new MailboxAddress(null, to));
        email.Headers.Add(HeaderId.AutoSubmitted, "auto-generated"); // so nobody's "I'm on holiday" comes back (RFC 3834)
        email.Headers.Add(HeaderId.ContentLanguage, words.Language);
        email.Body = new MultipartAlternative(
            new TextPart(TextFormat.Plain) { Text = PlainOf(text) }, // the best one stands last (RFC 2046, 5.1.4)
            new TextPart(TextFormat.Html) { Text = HtmlOf(text, words) });
        return email;
    }

    private static string PlainOf(EmailText text)
    {
        var lines = new StringBuilder().AppendLine(text.Title);
        if (text.Note is { } note)
        {
            lines.AppendLine().AppendLine(note);
        }

        foreach (var paragraph in text.Paragraphs)
        {
            lines.AppendLine().AppendLine(paragraph);
        }

        if (text.Code is { } code)
        {
            lines.AppendLine().AppendLine(code);
        }

        foreach (var paragraph in text.AfterCode)
        {
            lines.AppendLine().AppendLine(paragraph);
        }

        if (text.Facts is not [])
        {
            lines.AppendLine();
            foreach (var fact in text.Facts)
            {
                // These invisible signs keep the words around it in their order: a name can be in the other language, and a number is read from the left.
                lines.AppendLine(CultureInfo.InvariantCulture, $"{fact.Name}: {(fact.IsCode ? '\u2066' : '\u2068')}{fact.Value}\u2069");
            }
        }

        if (text.Link is { } link)
        {
            lines.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"{link.Words}: {link.Address.AbsoluteUri}");
        }

        foreach (var paragraph in text.Footer)
        {
            lines.AppendLine().AppendLine(paragraph);
        }

        return lines.ToString();
    }

    private static string HtmlOf(EmailText text, Words words)
    {
        // Some programs throw the page around it away, so the language and the direction stand at the first element inside too.
        var side = $"lang=\"{words.Language}\" dir=\"{words.Direction}\"";
        var html = new StringBuilder(
            $"""
            <!doctype html>
            <html {side}>
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{Escape.Encode(text.Subject)}</title></head>
            <body style="margin:0;background:{Paper}">
            <div {side} style="background:{Paper};color:{Ink};padding:24px 12px;font:16px/1.6 system-ui,'Segoe UI',Tahoma,Arial,sans-serif">
            <div style="background:{Surface};border-radius:24px;max-width:480px;margin:0 auto;padding:24px">

            """);
        if (text.Note is { } note)
        {
            Add($"<p style=\"margin:0 0 16px\"><span style=\"background:{Raised};color:{Quiet};border-radius:14px;padding:4px 12px;font-size:14px\">{Escape.Encode(note)}</span></p>");
        }

        Add($"<h1 style=\"margin:0 0 12px;font-size:24px;line-height:1.35\">{Escape.Encode(text.Title)}</h1>");
        AddAll(text.Paragraphs, "margin:0 0 12px");
        if (text.Code is { } code)
        {
            Add($"<p dir=\"ltr\" style=\"margin:20px 0;text-align:center;font-size:32px;font-weight:bold;letter-spacing:6px\">{Escape.Encode(code)}</p>");
        }

        AddAll(text.AfterCode, "margin:0 0 12px");
        if (text.Facts is not [])
        {
            Add("<table style=\"border-collapse:collapse;width:100%;margin:12px 0;font-size:15px\">");
            foreach (var fact in text.Facts)
            {
                Add(
                    $"<tr><th scope=\"row\" style=\"padding:6px 0;text-align:start;vertical-align:top;font-weight:normal;color:{Quiet};white-space:nowrap\">{Escape.Encode(fact.Name)}</th>"
                    + $"<td style=\"padding:6px 0;padding-inline-start:16px;text-align:end;font-weight:bold\"><bdi{(fact.IsCode ? " dir=\"ltr\"" : "")}>{Escape.Encode(fact.Value)}</bdi></td></tr>");
            }

            Add("</table>");
        }

        if (text.Link is { } link)
        {
            Add(
                $"<p style=\"margin:20px 0 0\"><a href=\"{Escape.Encode(link.Address.AbsoluteUri)}\" style=\"display:block;background:{Orange};color:{Ink};border-radius:24px;"
                + $"padding:12px 24px;text-align:center;font-weight:bold;text-decoration:none\">{Escape.Encode(link.Words)}</a></p>");
        }

        Add("</div>");
        Add($"<div style=\"max-width:480px;margin:0 auto;padding:16px 24px 0;font-size:14px;color:{Quiet}\">");
        AddAll(text.Footer, "margin:0 0 8px");
        return html.Append("</div>\n</div>\n</body>\n</html>\n").ToString();

        void Add(string line) => html.Append(line).Append('\n');

        void AddAll(IEnumerable<string> paragraphs, string style)
        {
            foreach (var paragraph in paragraphs)
            {
                Add($"<p style=\"{style}\">{Escape.Encode(paragraph)}</p>");
            }
        }
    }
}
