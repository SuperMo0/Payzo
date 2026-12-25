using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;
using Payzo.Server.Modules.Notifications.Wording;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// Makes an email out of words, as RFC 5322 and MIME want it: the plain text, and beside it the same as HTML (<see cref="EmailPage"/>). MimeKit
/// writes the headers, and ASP.NET Core the page.
/// </summary>
/// <param name="services">Has the <see cref="Encoder"/>, which the page is written with.</param>
internal sealed class EmailWriter(IOptions<EmailServer> server, IServiceProvider services, ILoggerFactory loggers, TimeProvider time)
{
    /// <summary>
    /// Makes signs that a browser only shows out of what could be HTML. By itself, .NET's own does the same with every Arabic letter, and the page
    /// gets six times as long.
    /// </summary>
    public static HtmlEncoder Encoder { get; } = HtmlEncoder.Create(UnicodeRanges.All);

    /// <param name="to">The address, and never a name beside it.</param>
    /// <param name="name">What it is called. An email that goes out twice has the same one both times, and many mailboxes then show it once.</param>
    /// <param name="text">What stands in it. Only a name in it can be from somebody else, and never in the subject.</param>
    /// <param name="words">In which language.</param>
    public async Task<MimeMessage> WriteAsync(string to, string name, EmailText text, Words words)
    {
        var from = server.Value.From;
        var email = new MimeMessage { Date = time.GetUtcNow(), MessageId = $"{name}@{EmailAddress.DomainOf(from)}", Subject = text.Subject };
        email.From.Add(new MailboxAddress(words.Payzo, from));
        email.To.Add(new MailboxAddress(null, to));
        email.Headers.Add(HeaderId.AutoSubmitted, "auto-generated"); // so nobody's "I'm on holiday" comes back (RFC 3834)
        email.Headers.Add(HeaderId.ContentLanguage, words.Language);
        email.Body = new MultipartAlternative(
            new TextPart(TextFormat.Plain) { Text = PlainOf(text) }, // the best one stands last (RFC 2046, 5.1.4)
            new TextPart(TextFormat.Html) { Text = await HtmlOfAsync(text, words) });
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
                lines.AppendLine(CultureInfo.InvariantCulture, $"{fact.Name}: {fact.Value}");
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

    /// <summary>With a renderer of its own, because one keeps every page that it has made.</summary>
    private async Task<string> HtmlOfAsync(EmailText text, Words words)
    {
        await using var renderer = new HtmlRenderer(services, loggers);
        var page = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(EmailPage.Text)] = text,
            [nameof(EmailPage.Language)] = words.Language,
            [nameof(EmailPage.Direction)] = words.Direction,
        });
        return await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<EmailPage>(page)).ToHtmlString());
    }
}
