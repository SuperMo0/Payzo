using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Payments.QrCodes;

/// <summary>
/// The code that a person shows to get money. There is one for each person, and it stays until they make a new one, which takes the place of
/// this row. Then the old one leads to nobody.
/// </summary>
internal sealed class QrCode
{
    /// <summary>What stands in the code: 128 random bits. Whoever has it can find out whose it is, so it belongs into no log.</summary>
    public required Guid Id { get; init; }

    public required Guid CustomerId { get; init; }

    public required DateTimeOffset MadeAt { get; init; }

    /// <summary>
    /// A keyed hash over the code and the person together. Without it, whoever can write to the database could give somebody else's code to
    /// themselves, and get what people pay there.
    /// </summary>
    public required string Seal { get; init; }

    /// <summary>Never the code, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"The code of {CustomerId}";

    internal sealed class Configuration : IEntityTypeConfiguration<QrCode>
    {
        public void Configure(EntityTypeBuilder<QrCode> builder)
        {
            builder.ToTable("qr_codes");
            builder.Property(code => code.Id).ValueGeneratedNever();
            builder.HasIndex(code => code.CustomerId).IsUnique();
        }
    }
}
