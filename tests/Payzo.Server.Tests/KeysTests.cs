using System.Security.Cryptography;

namespace Payzo.Server.Tests;

/// <summary>Outside a developer's own computer, the server doesn't start with missing or throwaway secrets.</summary>
public sealed class KeysTests(PayzoServer server)
{
    private static readonly string[] Names =
    [
        "Keys__PersonalData__Versions__1", "Keys__Pins__Versions__1", "Keys__AccessTokens__Versions__1", "Keys__PhoneLookup", "Keys__Codes",
    ];

    [Fact]
    public async Task Without_keys_it_does_not_start_and_says_which_are_missing()
    {
        var printed = await server.RefusesToStartInProductionAsync();

        foreach (var name in (string[])["PersonalData:Current", "Pins:Current", "AccessTokens:Current", "PhoneLookup", "Codes"])
        {
            Assert.Contains($"Keys:{name} is missing", printed, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task With_the_public_keys_for_development_it_does_not_start()
    {
        var development = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json"));
        var keys = development.Select(line => line.Split('"')).Where(parts => parts.Any(part => part.EndsWith('=')))
            .Select(parts => parts.Single(part => part.EndsWith('='))).ToArray();
        Assert.Equal(Names.Length, keys.Length);

        var printed = await server.RefusesToStartInProductionAsync([.. Current, .. Names.Zip(keys)]);

        foreach (var name in Names)
        {
            Assert.Contains(
                $"{name.Replace("__", ":", StringComparison.Ordinal)} is one of the public keys for a developer's own computer",
                printed, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(keys[0], printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_a_key_that_is_too_short_or_used_twice_it_does_not_start()
    {
        var same = NewKey();
        var keys = GoodKeys();
        keys["Keys__Codes"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        keys["Keys__PhoneLookup"] = same;
        keys["Keys__Pins__Versions__1"] = same;

        var printed = await server.RefusesToStartInProductionAsync([.. Current, .. keys.Select(key => (key.Key, key.Value))]);

        Assert.Contains("Keys:Codes is not 32 bytes in base64", printed, StringComparison.Ordinal);
        Assert.Contains("Keys:Pins:Versions:1 and Keys:PhoneLookup are the same key", printed, StringComparison.Ordinal);
        Assert.DoesNotContain(same, printed, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "The CodeSender field is required")]
    [InlineData("7", "The field CodeSender is invalid")]
    [InlineData("DeveloperInbox", "SignIn:CodeSender can't be the developer inbox outside a developer's own computer")]
    public async Task With_good_keys_it_still_needs_a_real_way_to_send_codes(string? sender, string reason)
    {
        var printed = await server.RefusesToStartInProductionAsync(
            [.. Current, .. GoodKeys().Select(key => (key.Key, key.Value)), ("SignIn__CodeSender", sender ?? "")]);

        Assert.Contains(reason, printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Keys:", printed, StringComparison.Ordinal);
    }

    private static (string, string)[] Current =>
        [("Keys__PersonalData__Current", "1"), ("Keys__Pins__Current", "1"), ("Keys__AccessTokens__Current", "1")];

    private static Dictionary<string, string> GoodKeys() => Names.ToDictionary(name => name, _ => NewKey());

    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
