using System.Reflection;
using Payzo.Server.Modules.Admin.Contracts;

namespace Payzo.Server.Tests.Admin;

/// <summary>
/// What gets into the audit log stays there for good. So there is no place in it for a text, and what looks like one takes
/// only our own words.
/// </summary>
public sealed class AuditLogTests
{
    /// <summary>Ids, amounts, choices from a list, and our own words. Whoever adds a kind of record with a text in it reads this.</summary>
    [Fact]
    public void No_kind_of_record_has_room_for_a_text()
    {
        var kinds = typeof(AuditDetails).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Where(kind => kind.IsAssignableTo(typeof(AuditDetails))).ToList();
        Assert.NotEmpty(kinds);
        Assert.Equal(typeof(AuditDetails), typeof(AuditRecord).GetProperty(nameof(AuditRecord.Details))!.PropertyType);

        foreach (var kind in kinds)
        {
            Assert.All(PartsOf(kind), part => Assert.True(IsHarmless(part.Type), $"{part.Name} is a {part.Type.Name}. Rows can't be deleted, so nothing personal may get in."));
        }

        // Nobody can add a kind anywhere else.
        Assert.DoesNotContain(typeof(AuditDetails).Assembly.GetTypes(), type => type.IsSubclassOf(typeof(AuditDetails)) && type.DeclaringType != typeof(AuditDetails));

        static bool IsHarmless(Type type) => type.IsEnum || type == typeof(Guid) || type == typeof(long) || type == typeof(bool) || type == typeof(AuditWord) || type == typeof(AuditCode) || type == typeof(AuditHash) || type == typeof(AuditFingerprint);
    }

    [Theory]
    [InlineData("ledger-entry")]
    [InlineData("came-back-whole")]
    [InlineData("bank/jasmine/pending")]
    [InlineData("bank/bank-2/final")]
    [InlineData("shop/019b45a1-7c1e-7d2a-9d57-0a1b2c3d4e5f/owed")]
    public void Our_own_words_get_in(string word) => Assert.Equal(word, new AuditWord(word).ToString());

    [Theory]
    [InlineData("100000000001")] // an account number, and different ways to write one
    [InlineData("1000 0000 0001")]
    [InlineData("1000-0000-0001")]
    [InlineData("account-1000-0000-0001")]
    [InlineData("bank/jasmine/100000000001")]
    [InlineData("SY41000000000100000000001")]
    [InlineData("+963944123456")]
    [InlineData("0944123456")]
    [InlineData("phone-0944123456")]
    [InlineData("سلمى الأحمد")]
    [InlineData("Salma Al-Ahmad")]
    [InlineData("for the rent")]
    [InlineData("RJCT AM04")] // it comes from a bank, so it needs a type of its own that knows what can be in it
    [InlineData("a\nb")]
    [InlineData("ledger-entry\n")]
    [InlineData("")]
    [InlineData("bank//pending")]
    public void A_name_a_number_or_a_note_does_not(string word)
    {
        var error = Assert.Throws<ArgumentException>(() => new AuditWord(word));

        Assert.DoesNotContain(word.Trim() is { Length: > 0 } text ? text : "nothing", error.Message, StringComparison.Ordinal); // it ends in a log
    }

    /// <summary>A bank can write anything where a code belongs. What isn't one is left out, and stops nobody's payment.</summary>
    [Theory]
    [InlineData("ACCC", "ACCC")]
    [InlineData("RJCT AM04", "RJCT AM04")]
    [InlineData("RJCT MS03 ?", "RJCT MS03 ?")]
    [InlineData("سلمى", "?")]
    [InlineData("RJCT 1000 0000 0001", "RJCT ? ? ?")]
    [InlineData("rjct Salma", "? ?")]
    [InlineData("", "?")]
    public void Of_what_a_bank_wrote_only_the_codes_get_in(string written, string kept) => Assert.Equal(kept, new AuditCode(written).ToString());

    private static IEnumerable<(string Name, Type Type)> PartsOf(Type kind) =>
        from property in kind.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        where property.Name != "EqualityContract"
        let type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType
        let inside = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) ? type.GetGenericArguments()[0] : type
        from part in inside.DeclaringType?.IsAssignableTo(typeof(AuditDetails)) is true ? PartsOf(inside) : [($"{kind.Name}.{property.Name}", inside)]
        select part;
}
