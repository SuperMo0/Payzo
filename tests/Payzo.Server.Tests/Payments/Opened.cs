using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What <c>scripts/open-bank-message.mjs</c> prints: some lines with names, the text of the message, and the signed message as it came. The
/// script uses Node's own encryption, so no part of ours checks itself here.
/// </summary>
internal sealed record Opened(int ExitCode, string Printed, string Errors)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    private readonly string[] _parts = Printed.Split("\n\n");

    /// <summary>The names of the lines at the top, in their order.</summary>
    public string[] Names => [.. _parts[0].Split('\n').Select(line => line.Split(':')[0])];

    public string Text => string.Join('\n', _parts[1].Split('\n').Select(WithoutMark));

    public string Signed => WithoutMark(_parts[2].Split('\n')[1]);

    public string this[string name] => _parts[0].Split('\n').Single(line => line.StartsWith($"{name}: ", StringComparison.Ordinal))[(name.Length + 1)..].Trim();

    /// <summary>Opens a row of the table.</summary>
    /// <param name="key">The private key. By itself, the one that fits.</param>
    /// <param name="fingerprint">That of the bank's key, if somebody has it from the bank.</param>
    public static Task<Opened> OfAsync(JsonElement row, string? key = null, string? fingerprint = null) =>
        OfFilesAsync(key ?? PayzoServer.BankArchive.PrivateKey, row.GetRawText(), fingerprint);

    /// <summary>The same with whatever somebody puts into the two files. Without the second one, there is only the first.</summary>
    public static async Task<Opened> OfFilesAsync(string first, string? second = null, string? fingerprint = null)
    {
        var folder = Directory.CreateTempSubdirectory("payzo-kept-");
        try
        {
            string[] files = [Path.Combine(folder.FullName, "key.pem"), .. second is null ? (string[])[] : [Path.Combine(folder.FullName, "message.json")]];
            await File.WriteAllTextAsync(files[0], first, Cancelled);
            if (second is not null)
            {
                await File.WriteAllTextAsync(files[1], second, Cancelled);
            }

            using var node = Process.Start(new ProcessStartInfo(
                "node", [Path.Combine(AppContext.BaseDirectory, "open-bank-message.mjs"), .. files, .. fingerprint is null ? (string[])[] : [fingerprint]])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            })!;
            var (printed, errors) = (node.StandardOutput.ReadToEndAsync(Cancelled), node.StandardError.ReadToEndAsync(Cancelled));
            await node.WaitForExitAsync(Cancelled);
            return new(node.ExitCode, await printed, await errors);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Whatever a bank wrote stands behind such a mark, so none of it passes for a line of the script.</summary>
    private static string WithoutMark(string line) => line.StartsWith("| ", StringComparison.Ordinal) ? line[2..] : throw new FormatException($"This has no mark: {line}");
}
