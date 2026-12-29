using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Payzo.Server.Modules.Accounts;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Payzo.Server.Tests;

/// <summary>
/// The server is one application split into modules. Code outside a module may use only the types in
/// that module's <c>Contracts</c> namespace, and never its tables.
/// </summary>
public sealed partial class ModuleBoundaryTests(PayzoServer server)
{
    private const string ModulesNamespace = "Payzo.Server.Modules.";

    private static readonly Architecture Server = new ArchLoader().LoadAssemblies(typeof(Program).Assembly).Build();

    /// <summary>Every module there is, so a new one is covered without touching this file.</summary>
    private static readonly string[] ModuleNames = [.. Server.Types
        .Select(type => ModuleOf(type.Namespace.FullName))
        .OfType<string>()
        .Distinct()];

    public static TheoryData<string> Modules => [.. ModuleNames];

    [Theory]
    [MemberData(nameof(Modules))]
    public void Nothing_reaches_inside_a_module(string module) =>
        Types().That().DoNotResideInNamespaceMatching($@"^{ModulesNamespace}{module}(\.|$)").And().AreNot(typeof(Program))
            .Should().NotDependOnAny(Inside(module))
            .Because($"only {module}.Contracts may be used from outside {module}")
            .Check(Server);

    [Theory]
    [MemberData(nameof(Modules))]
    public void Program_only_starts_a_module(string module) =>
        Types().That().Are(typeof(Program))
            .Should().NotDependOnAny(Inside(module).And().DoNotHaveName($"{module}Module"))
            .Because($"Program starts {module} through {module}Module and uses nothing else of it")
            .Check(Server);

    /// <summary>
    /// Program needs a written-out Main: this check can't see code in a file of top-level statements.
    /// </summary>
    [Fact]
    public void Program_is_checked_too()
    {
        Types().That().Are(typeof(Program))
            .Should().DependOnAny(Types().That().Are(typeof(AccountsModule)))
            .Check(Server);
    }

    /// <summary>
    /// The test bank stands for a real bank, and its gateway will be given to banks. So Payzo knows only the bank
    /// connection, and the gateway knows nothing of Payzo, nor of the core system below it. Both know the messages that
    /// go between them, which know nobody.
    /// </summary>
    [Fact]
    public void Payzo_and_the_bank_know_nothing_of_each_other()
    {
        using var payzo = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);
        using var gateway = AssemblyDefinition.ReadAssembly(typeof(BankGateway.GatewayExtensions).Assembly.Location);
        using var bank = AssemblyDefinition.ReadAssembly(typeof(TestBank.Program).Assembly.Location);
        using var messages = AssemblyDefinition.ReadAssembly(typeof(BankMessages.SignedMessages).Assembly.Location);

        Assert.DoesNotContain(NamesUsedBy(payzo), name => name is "BankGateway" or "TestBank");
        Assert.DoesNotContain(NamesUsedBy(gateway), name => name.StartsWith("Payzo", StringComparison.Ordinal) || name == "TestBank");
        Assert.DoesNotContain(NamesUsedBy(bank), name => name.StartsWith("Payzo", StringComparison.Ordinal));
        Assert.DoesNotContain(NamesUsedBy(messages), name => name.StartsWith("Payzo", StringComparison.Ordinal) || name is "BankGateway" or "TestBank");
        Assert.Contains("BankGateway", NamesUsedBy(bank)); // so this check can see a use

        Assert.DoesNotContain(
            gateway.MainModule.GetTypes().Concat(messages.MainModule.GetTypes()).SelectMany(type => type.Methods).Where(method => method.HasBody).SelectMany(method => method.Body.Instructions),
            instruction => instruction.Operand is string text && text.Contains("payzo", StringComparison.OrdinalIgnoreCase));

        static IEnumerable<string> NamesUsedBy(AssemblyDefinition assembly) => assembly.MainModule.AssemblyReferences.Select(reference => reference.Name);
    }

    /// <summary>A key service will take the place of the settings one day. So nothing else may know where the keys are.</summary>
    [Fact]
    public void Keys_for_banks_are_used_only_through_their_interface()
    {
        using var server = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);

        var readers =
            from type in server.MainModule.GetTypes()
            from method in type.Methods
            where method.HasBody
            from instruction in method.Body.Instructions
            where instruction.Operand is MethodReference { Name: $"get_{nameof(Security.Keys.BankConnection)}" }
            select type.FullName;

        Assert.Equal(
            ["Payzo.Server.Modules.Banks.Keys.BankingKeysFromSettings", "Payzo.Server.Security.Keys/Validator"],
            readers.Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>Which library checks what a phone has signed, and how, is the business of one class. All others only hear whether it was right.</summary>
    [Fact]
    public void Only_one_place_knows_the_library_that_checks_signed_payments() =>
        Assert.Equal(["PaymentSignatures"], ServerCode.UsersOf("Fido2", "Fido2.Models"));

    [Fact]
    public void A_module_has_tables_only_in_its_own_schema()
    {
        using var scope = server.Services.CreateScope();
        var contexts = typeof(Program).Assembly.GetTypes().Where(type => type.IsAssignableTo(typeof(DbContext))).ToArray();
        Assert.NotEmpty(contexts);

        Assert.All(contexts, type =>
        {
            // Outside the modules, there is only Data Protection's table, in Payzo.Server.Security.
            var schema = (ModuleOf(type.Namespace) ?? type.Namespace!["Payzo.Server.".Length..]).ToLowerInvariant();
            var model = ((DbContext)scope.ServiceProvider.GetRequiredService(type)).Model.GetRelationalModel();
            ITableBase[] tables = [.. model.Tables, .. model.Views, .. model.Functions];
            Assert.All(tables, table => Assert.Equal((table.Name, schema), (table.Name, table.Schema)));
        });
    }

    [Fact]
    public void SQL_names_only_the_schema_of_its_own_module()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);

        string[] reachingOut =
        [
            .. from type in assembly.MainModule.GetTypes()
            from method in type.Methods
            where method.HasBody
            from instruction in method.Body.Instructions
            where instruction.OpCode == OpCodes.Ldstr
            let text = (string)instruction.Operand
            where Sql.IsMatch(text)
            from other in ModuleNames
            where other != ModuleOf(NamespaceOf(type))
            where Regex.IsMatch(text, $@"\b{other}""?\s*\.\s*""?\w|\b(schema|search_path)\b.*\b{other}\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)
            select $"{type.FullName} names {other}'s schema: {text}",
        ];

        Assert.True(reachingOut is [], string.Join(Environment.NewLine, reachingOut));
    }

    [GeneratedRegex(
        @"\b(select|insert|update|delete|truncate|merge|copy|call|lock|create|alter|drop|grant|revoke|from|join|into|table|schema|search_path)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Sql { get; }

    private static GivenTypesConjunction Inside(string module) =>
        Types().That().ResideInNamespaceMatching($@"^{ModulesNamespace}{module}(\.|$)")
            .And().DoNotResideInNamespaceMatching($@"^{ModulesNamespace}{module}\.Contracts(\.|$)");

    private static string? ModuleOf(string? name) =>
        name?.StartsWith(ModulesNamespace, StringComparison.Ordinal) == true
            ? name[ModulesNamespace.Length..].Split('.')[0]
            : null;

    // The compiler puts lambdas and async methods in nested types, which have no namespace of their own.
    private static string NamespaceOf(TypeDefinition type) =>
        type.DeclaringType is null ? type.Namespace : NamespaceOf(type.DeclaringType);
}
