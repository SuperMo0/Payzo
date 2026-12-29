using System.Security.Cryptography;
using System.Text;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// The text whose hash a phone signs. Banks work it out for themselves, so not a letter of it may ever change. The example is the one in
/// docs/adr/0004-bank-connection.md, where a bank can compare its own program with it. The hash was worked out with Python.
/// </summary>
public sealed class PaymentTermsTests
{
    private static readonly PaymentTerms Example = new(
        new("0c5a4a3e-6a1f-4f0e-9b52-3d2f7c1e8a90"), From: new("jasmine", "402915837261"), To: new("cloud", "718304925560"), Amount: 75_000, Fee: 0,
        Until: new(2026, 12, 29, 13, 5, 12, 987, TimeSpan.Zero));

    [Fact]
    public void The_example_for_banks_is_right()
    {
        var text = Example.TextWith("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8");

        Assert.Equal(
            """{"amount":"750.00","currency":"SYP","fee":"0.00","from":{"account":"402915837261","bank":"jasmine"},"salt":"AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8","to":{"account":"718304925560","bank":"cloud"},"type":"payment-approval-1","uetr":"0c5a4a3e-6a1f-4f0e-9b52-3d2f7c1e8a90","until":"2026-12-29T13:05:12Z"}""",
            text);
        Assert.Equal("b8b48f80731ac8e7925293289b98c4c0871beca868df0c7583481c3523769c6a", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
    }

    /// <summary>As in <c>pain.001</c>: always two decimals, and nothing between the digits.</summary>
    [Theory]
    [InlineData(1, "0.01")]
    [InlineData(100, "1.00")]
    [InlineData(123_456_789, "1234567.89")]
    public void An_amount_stands_there_as_in_the_order(long amount, string text) =>
        Assert.Contains($"\"amount\":\"{text}\",\"currency\":\"SYP\",\"fee\":\"{text}\"", (Example with { Amount = amount, Fee = amount }).TextWith(""), StringComparison.Ordinal);

    /// <summary>What RFC 8785 and .NET write in different ways would give a bank another hash. So no account has a number with such letters in it.</summary>
    [Theory]
    [InlineData("402915837261", true)]
    [InlineData("SY21 0123-4567/89.0", true)]
    [InlineData("\"\\~", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("12345678901234567890123456789012345", false)] // one too many
    [InlineData("٤٠٢٩", false)]
    [InlineData("4029\u00a01583", false)]
    [InlineData("4029\u007f", false)]
    [InlineData("4029\n", false)]
    public void The_number_of_an_account_has_only_plain_letters(string? number, bool counts) => Assert.Equal(counts, AccountAtBank.IsNumber(number));

    /// <summary>A bank could name its accounts in any way. Two different payments never give the same text.</summary>
    [Fact]
    public void Nothing_in_a_number_passes_for_another_part_of_the_text()
    {
        var strange = Example with { From = new("jasmine", "1\",\"bank\":\"cloud") };

        Assert.Contains("\"from\":{\"account\":\"1\\\",\\\"bank\\\":\\\"cloud\",\"bank\":\"jasmine\"}", strange.TextWith(""), StringComparison.Ordinal);
    }
}
