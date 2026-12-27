using Payzo.Server.Modules.Payments.QrCodes;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// EMVCo's format, with the example that they publish in annex B of the EMV® QR Code Specification for Payment Systems, Merchant-Presented
/// Mode, version 1.1 (November 2020).
/// </summary>
public sealed class QrCodeFormatTests
{
    private const string Example =
        "00020101021229300012D156000000000510A93FO3230Q31280012D15600000001030812345678520441115802CN5914BEST TRANSPORT6007BEIJING"
        + "64200002ZH0104最佳运输0202北京540523.7253031565502016233030412340603***0708A60086670902ME91320016A0112233449988770708123456786304A13A";

    [Fact]
    public void The_published_example_is_read_field_by_field()
    {
        Assert.True(EmvQrCode.TryRead(Example, out var fields));

        Assert.Equal(
            "00=01 01=12 29=0012D156000000000510A93FO3230Q 31=0012D15600000001030812345678 52=4111 58=CN 59=BEST TRANSPORT 60=BEIJING "
            + "64=0002ZH0104最佳运输0202北京 54=23.72 53=156 55=01 62=030412340603***0708A60086670902ME 91=0016A011223344998877070812345678 63=A13A",
            Written(fields));
        Assert.True(EmvQrCode.TryReadFields(fields["29"], out var account));
        Assert.Equal("00=D15600000000 05=A93FO3230Q", Written(account));
        Assert.True(EmvQrCode.TryReadFields(fields["62"], out var more));
        Assert.Equal("03=1234 06=*** 07=A6008667 09=ME", Written(more));
        // Its lengths count letters, and not what those need in UTF-8.
        Assert.True(EmvQrCode.TryReadFields(fields["64"], out var chinese));
        Assert.Equal("00=ZH 01=最佳运输 02=北京", Written(chinese));

        static string Written(IReadOnlyDictionary<string, string> fields) => string.Join(' ', fields.Select(field => $"{field.Key}={field.Value}"));
    }

    [Fact]
    public void The_same_fields_get_the_checksum_of_the_published_example() =>
        Assert.Equal(Example, EmvQrCode.WithChecksum(Example[..^8]));

    [Theory]
    [InlineData("")]
    [InlineData("6304FFFF")]
    [InlineData("0002016304")]
    public void Too_little_is_no_code(string text) => Assert.False(EmvQrCode.TryRead(text, out _));

    [Theory]
    [InlineData("000201000201")] // the same id twice
    [InlineData("0002")] // a length, and nothing behind it
    [InlineData("0000")] // nothing in it
    [InlineData("00-1ab")]
    [InlineData("٠٠٠٢٠١")] // digits, but not these
    [InlineData("0002019")] // something left over
    public void Fields_that_do_not_fit_are_refused_also_with_a_good_checksum(string fields)
    {
        Assert.False(EmvQrCode.TryReadFields(fields, out _));
        Assert.False(EmvQrCode.TryRead(EmvQrCode.WithChecksum(fields), out _));
    }

    /// <summary>Worked out by a short program apart from the server. Codes that people have printed must still be read in years.</summary>
    [Fact]
    public void A_code_of_a_person_is_written_like_this_for_good()
    {
        const string text = "000201010211266200327efcdaee36324305b71a3990ab0278200122ABEiM0RVZneImaq7zN3u_w5204000053037605802SY5905Payzo6002SY63042B6A";
        var id = new Guid("00112233-4455-6677-8899-aabbccddeeff");

        Assert.Equal(text, QrCodeText.Of(id));
        Assert.Equal((QrCodeKind.Person, id), (QrCodeText.Read(text, out var read), read));
        // The last sign of the id has four bits too many. Written in another way, they would be a second code for the same person.
        Assert.Equal(QrCodeKind.Damaged, QrCodeText.Read(EmvQrCode.WithChecksum(text[..^8].Replace("N3u_w", "N3u_x", StringComparison.Ordinal)), out _));
    }
}
