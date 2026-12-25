using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using MailKit.Net.Smtp;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace Payzo.Server.Tests.Notifications;

/// <summary>An email that arrived.</summary>
/// <param name="Raw">Every byte of it, one letter each.</param>
internal sealed partial record ReceivedEmail(string To, string Raw)
{
    private readonly MimeMessage _read = MimeMessage.Load(new MemoryStream(Encoding.Latin1.GetBytes(Raw)));

    public string Subject => _read.Subject!;

    /// <summary>What a program shows that knows no HTML.</summary>
    public string Text => _read.TextBody!.ReplaceLineEndings("\n");

    public string Html => _read.HtmlBody!;

    /// <summary>The same as a browser reads it.</summary>
    public IHtmlDocument Page => new HtmlParser().ParseDocument(Html);

    /// <summary>Everything above the text, as it came.</summary>
    public string Headers => Raw[..Raw.IndexOf("\r\n\r\n", StringComparison.Ordinal)];

    /// <summary>The six digits in it.</summary>
    public string Code => SixDigits.Match(Text).Value;

    /// <remarks>MimeKit counts those that begin with "Content-" to what is below them.</remarks>
    public string? Header(string name) => _read.Headers[name] ?? _read.Body!.Headers[name];

    [GeneratedRegex("(?<![0-9])[0-9]{6}(?![0-9])")]
    private static partial Regex SixDigits { get; }

    /// <summary>Never what is in it, so that a failed test prints no page of letters.</summary>
    public override string ToString() => $"{To}: {Subject}";
}

/// <summary>
/// Stands in for the provider that sends our emails, so that no test writes to anybody. It speaks SMTP (RFC 5321), encrypts from the
/// start or after STARTTLS (RFC 3207), wants to know who is there (RFC 4954), and refuses what a real one refuses. A test can let it say
/// anything else at any step, fall silent, hang up or never stop talking. That is why this is written by hand: SmtpServer asks a
/// program only about the sender, the recipient, the password and the whole email, and netDumbster asks about nothing.
/// </summary>
internal sealed class PretendMailServer : IAsyncDisposable
{
    public const string User = "payzo";
    public const string Password = "mail-password-of-the-tests";

    /// <summary>As an answer: none at all, and the connection stays open.</summary>
    public const string Silence = "(silence)";

    /// <summary>As an answer: it begins, and never comes to an end.</summary>
    public const string Endless = "(endless)";

    /// <summary>As an answer: none, because the connection breaks at that moment.</summary>
    public const string HangsUp = "(hangs up)";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stops = new();
    private readonly X509Certificate2 _certificate;
    private readonly bool _encryptsFromTheStart;
    private readonly ConcurrentQueue<ReceivedEmail> _received = new();
    private readonly ConcurrentQueue<string> _said = new();
    private int _open;
    private int _mostOpen;

    /// <param name="encryptsFromTheStart">Otherwise only after STARTTLS.</param>
    public PretendMailServer(bool encryptsFromTheStart = true)
    {
        _encryptsFromTheStart = encryptsFromTheStart;
        using var key = RSA.Create(2048);
        using var made = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        _certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), password: null);
        _listener.Start();
        Address = $"{(encryptsFromTheStart ? "smtps" : "smtp")}://localhost:{((IPEndPoint)_listener.LocalEndpoint).Port}";
        _ = ListenAsync();
    }

    public string Address { get; }

    /// <summary>What the worker needs to send emails here.</summary>
    public (string Name, string Value)[] Settings =>
        [("Email:Server:Address", Address), ("Email:Server:User", User), ("Email:Server:Password", Password), ("Email:Server:From", "receipts@payzo.example")];

    /// <summary>What it says to a command instead of the usual, such as <c>550 5.1.1 Nobody</c>. Null for the usual.</summary>
    /// <remarks>It gets the command and what stands behind it. The end of an email is the command <c>.</c>, and the greeting an empty one.</remarks>
    public Func<string, string, string?>? Answers { get; set; }

    /// <summary>
    /// Whether somebody stands in between who takes the offer to encrypt away, and is happy with everything that comes without: a password and
    /// an email.
    /// </summary>
    public bool IsOverheard { get; set; }

    /// <summary>Everything that it was told, also without an email in the end. Never the password: that would be in here in plain text.</summary>
    public string[] Said => [.. _said];

    /// <summary>How many connections there were at the same moment, at most.</summary>
    public int MostOpen => _mostOpen;

    public int Open => _open;

    public ReceivedEmail[] All => [.. _received];

    public ReceivedEmail[] To(string address) => [.. _received.Where(email => email.To == address)];

    /// <summary>How often somebody wanted to send something to this address.</summary>
    public int TriesFor(string address) => _said.Count(line => line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase) && line.Contains($"<{address}>", StringComparison.Ordinal));

    /// <summary>The worker checks certificates, and nobody has signed the one here. So it takes this one, and no other.</summary>
    public void Trust(IServiceCollection services) => services.AddSingleton<Func<ISmtpClient>>(
        () => new SmtpClient { ServerCertificateValidationCallback = (_, shown, _, _) => shown?.GetCertHashString() == _certificate.Thumbprint });

    private async Task ListenAsync()
    {
        try
        {
            while (true)
            {
                _ = ServeAsync(await _listener.AcceptTcpClientAsync(_stops.Token));
            }
        }
        catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // the test is over
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        var open = Interlocked.Increment(ref _open);
        InterlockedMax(ref _mostOpen, open);
        try
        {
            await TalkAsync(client.GetStream());
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException or ObjectDisposedException)
        {
            // whoever was there has hung up, or didn't like the certificate
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }
    }

    private async Task TalkAsync(Stream plain)
    {
        var (stream, isEncrypted) = _encryptsFromTheStart ? (await EncryptAsync(plain), true) : (plain, false);
        var reader = new StreamReader(stream, Encoding.Latin1);
        var (isKnown, hasSender, recipient) = (false, false, (string?)null);
        if (!await SayAsync(Answers?.Invoke("", "") ?? "220 mail.example ESMTP"))
        {
            return;
        }

        while (await ReadLineAsync(reader) is { } line)
        {
            var (command, rest) = line.Split(' ', 2) is [var first, var second] ? (first.ToUpperInvariant(), second) : (line.ToUpperInvariant(), "");
            _said.Enqueue(command == "AUTH" ? "AUTH" : line);
            var usual = command switch
            {
                "EHLO" => string.Join("\r\n", (string[])
                    ["250-mail.example", isEncrypted || IsOverheard ? "250-AUTH PLAIN" : "250-STARTTLS", "250-ENHANCEDSTATUSCODES", "250-8BITMIME", "250 SIZE 1000000"]),
                "STARTTLS" when !isEncrypted && !IsOverheard => "220 2.0.0 Go on",
                "AUTH" when isEncrypted || IsOverheard => IsPassword(rest) ? "235 2.7.0 Welcome" : "535 5.7.8 Wrong user or password",
                "MAIL" when !isEncrypted && !IsOverheard => "530 5.7.0 Must issue a STARTTLS command first",
                "MAIL" when !isKnown => "530 5.7.0 Who are you?",
                "MAIL" => "250 2.1.0 Ok",
                "RCPT" when hasSender => "250 2.1.5 Ok",
                "DATA" when recipient is not null => "354 Go on, and end with a dot",
                "RSET" or "NOOP" => "250 2.0.0 Ok",
                "QUIT" => "221 2.0.0 Bye",
                _ => "503 5.5.1 Not now",
            };
            var answer = Answers?.Invoke(command, rest) ?? usual;
            if (!await SayAsync(answer) || command == "QUIT")
            {
                return;
            }

            var isTaken = answer[0] is '2' or '3';
            switch (command)
            {
                case "STARTTLS" when isTaken:
                    (stream, isEncrypted) = (await EncryptAsync(stream), true);
                    reader = new StreamReader(stream, Encoding.Latin1);
                    break;
                case "AUTH":
                    isKnown = isTaken;
                    break;
                case "MAIL":
                    hasSender = isTaken;
                    break;
                case "RCPT" when isTaken:
                    recipient = rest[(rest.IndexOf('<', StringComparison.Ordinal) + 1)..rest.LastIndexOf('>')];
                    break;
                case "RSET":
                    (hasSender, recipient) = (false, null);
                    break;
                case "DATA" when isTaken:
                    var email = await ReadEmailAsync(reader);
                    var verdict = Answers?.Invoke(".", recipient!) ?? WhatIsWrongWith(email) ?? "250 2.0.0 Queued";
                    if (verdict[0] == '2' || verdict is Silence or HangsUp) // then it has the email, and only the answer gets lost
                    {
                        _received.Enqueue(new(recipient!, email));
                    }

                    (hasSender, recipient) = (false, null);
                    if (!await SayAsync(verdict))
                    {
                        return;
                    }

                    break;
            }
        }

        async Task<bool> SayAsync(string what)
        {
            switch (what)
            {
                case Silence:
                    // Until the other one has had enough.
                    while (await reader.ReadLineAsync(_stops.Token) is not null)
                    {
                    }

                    return false;
                case HangsUp:
                    return false;
                case Endless:
                    while (true)
                    {
                        await stream.WriteAsync("250-And another thing: this is one line of many\r\n"u8.ToArray(), _stops.Token);
                    }

                default:
                    await stream.WriteAsync(Encoding.Latin1.GetBytes($"{what}\r\n"), _stops.Token);
                    return what[..3] is not "421"; // it says that it hangs up, and does
            }
        }
    }

    private async Task<Stream> EncryptAsync(Stream stream)
    {
        var encrypted = new SslStream(stream);
        await encrypted.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, _stops.Token);
        return encrypted;
    }

    /// <summary>The way that RFC 4616 describes.</summary>
    private static bool IsPassword(string plain) => plain.Split(' ') is ["PLAIN", var text] && Encoding.UTF8.GetString(Convert.FromBase64String(text)) == $"\0{User}\0{Password}";

    /// <summary>Up to the line with only a dot. A dot that a line begins with was doubled on the way (RFC 5321, 4.5.2).</summary>
    private async Task<string> ReadEmailAsync(StreamReader reader)
    {
        var email = new StringBuilder();
        while (await ReadLineAsync(reader) is { } line && line != ".")
        {
            email.Append(line.StartsWith('.') ? line[1..] : line).Append("\r\n");
        }

        return email.ToString();
    }

    /// <summary>Only both signs together end a line (RFC 5321, 2.3.8). One of them alone stays in it, for <see cref="WhatIsWrongWith"/>.</summary>
    private async Task<string?> ReadLineAsync(StreamReader reader)
    {
        var (line, one) = (new StringBuilder(), new char[1]);
        while (await reader.ReadAsync(one, _stops.Token) == 1)
        {
            line.Append(one[0]);
            if (one[0] == '\n' && line is [.., '\r', _])
            {
                return line.ToString(0, line.Length - 2);
            }
        }

        return null;
    }

    /// <summary>What RFC 5322 doesn't allow: a line that is too long, or an email without a date or a sender, or with two of one kind.</summary>
    private static string? WhatIsWrongWith(string email)
    {
        var names = email.Split("\r\n\r\n")[0].Split("\r\n").Where(line => line.Length > 0 && !char.IsWhiteSpace(line[0])).Select(line => line.Split(':')[0]).ToList();
        return email.Split("\r\n").Any(line => line.Length > 998) ? "554 5.6.0 A line is too long"
            : email.Split("\r\n").Any(line => line.Contains('\r', StringComparison.Ordinal) || line.Contains('\n', StringComparison.Ordinal)) ? "554 5.6.0 A line has no proper end"
            : ((string[])["Date", "From", "To", "Subject", "Message-Id"]).Any(needed => names.Count(name => name.Equals(needed, StringComparison.OrdinalIgnoreCase)) != 1)
                ? "554 5.6.0 One of the headers is missing, or is there twice"
            : null;
    }

    private static void InterlockedMax(ref int most, int now)
    {
        var before = most;
        while (now > before && Interlocked.CompareExchange(ref most, now, before) is var found && found != before)
        {
            before = found;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stops.CancelAsync();
        _listener.Dispose();
        _certificate.Dispose();
        _stops.Dispose();
    }
}
