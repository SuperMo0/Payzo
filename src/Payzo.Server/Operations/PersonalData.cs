using System.Text.RegularExpressions;

namespace Payzo.Server.Operations;

/// <summary>
/// Finds personal data in text that is about to be printed. The rule is to keep it out of logs in the
/// first place; this catches what slips through. The collector uses the same two files, which
/// <c>deploy/telemetry/collector.yaml</c> explains.
/// </summary>
internal static class PersonalData
{
    private static readonly Regex Names = Read("names");
    private static readonly Regex PhoneNumber = Read("phone-number");

    /// <param name="message">The text.</param>
    /// <param name="values">The named values that are written out in it.</param>
    public static string Mask(string message, IEnumerable<KeyValuePair<string, object?>> values)
    {
        foreach (var (name, value) in values)
        {
            if (Names.IsMatch(name) && value?.ToString() is { Length: > 0 } text)
            {
                message = message.Replace(text, "****", StringComparison.Ordinal);
            }
        }

        return PhoneNumber.Replace(message, "$1****");
    }

    // NonBacktracking works like the collector's own regular expressions, and stays fast on any text.
    private static Regex Read(string file)
    {
        using var reader = new StreamReader(typeof(PersonalData).Assembly.GetManifestResourceStream(file)!);
        return new Regex(reader.ReadToEnd(), RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);
    }
}
