using System.Net;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// A page of the bank as a person's browser shows it. It follows redirects, as long as they stay at the bank, and sends
/// forms with everything that is in them.
/// </summary>
internal sealed class BankPage
{
    private readonly HttpClient _browser;
    private readonly IHtmlDocument? _page;

    private BankPage(HttpClient browser, Uri address, HttpStatusCode status, IHtmlDocument? page, List<Uri> visited) =>
        (_browser, Address, Status, _page, Visited) = (browser, address, status, page, visited);

    /// <summary>Where the browser is now. After the last tap that is Payzo's address, which isn't opened.</summary>
    public Uri Address { get; }

    public HttpStatusCode Status { get; }

    /// <summary>Every address so far, each of which stays in the browser's history or in somebody's log.</summary>
    public List<Uri> Visited { get; }

    public string Text => _page?.Body?.TextContent ?? "";

    public string[] Buttons => [.. _page?.QuerySelectorAll("button").Select(button => button.TextContent.Trim()) ?? []];

    public string? BackLink => (_page?.QuerySelector("a.main") as IHtmlAnchorElement)?.Href;

    public static Task<BankPage> OpenAsync(HttpClient browser, Uri address) => GoAsync(browser, address, form: null, []);

    /// <param name="start">How the words on the button begin.</param>
    /// <param name="containing">What else is on it, if several begin like that.</param>
    public Task<BankPage> TapAsync(string start, string containing = "")
    {
        var fitting = _page?.QuerySelectorAll("button").OfType<IHtmlButtonElement>()
            .Where(one => one.TextContent.Trim().StartsWith(start, StringComparison.Ordinal) && one.TextContent.Contains(containing, StringComparison.Ordinal)).ToList();
        Assert.True(fitting is [_], $"{fitting?.Count ?? 0} buttons begin with \"{start}\" at {Address.AbsolutePath} ({Status}), which says: {Text}");
        var button = fitting![0];
        Dictionary<string, string> form = button.Form!.QuerySelectorAll("input").OfType<IHtmlInputElement>().ToDictionary(field => field.Name!, field => field.Value);
        if (button.Name is { Length: > 0 } name)
        {
            form[name] = button.Value;
        }

        return GoAsync(_browser, new Uri(Address, button.GetAttribute("formaction") ?? button.Form.GetAttribute("action") ?? ""), form, Visited);
    }

    private static async Task<BankPage> GoAsync(HttpClient browser, Uri address, Dictionary<string, string>? form, List<Uri> visited)
    {
        while (true)
        {
            visited.Add(address);
            if (address.Authority != browser.BaseAddress!.Authority)
            {
                return new(browser, address, default, page: null, visited);
            }

            using var request = new HttpRequestMessage(form is null ? HttpMethod.Get : HttpMethod.Post, address);
            request.Content = form is null ? null : new FormUrlEncodedContent(form);
            using var response = await browser.SendAsync(request, TestContext.Current.CancellationToken);
            if (response.Headers.Location is { } next)
            {
                (address, form) = (new Uri(address, next), null);
                continue;
            }

            var html = await new HtmlParser().ParseDocumentAsync(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            return new(browser, address, response.StatusCode, html, visited);
        }
    }
}
