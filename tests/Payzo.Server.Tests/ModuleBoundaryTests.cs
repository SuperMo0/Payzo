using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Payzo.Server.Tests;

/// <summary>
/// The server is one application split into modules. Code outside a module may use only the types in
/// that module's <c>Contracts</c> namespace.
/// </summary>
public sealed class ModuleBoundaryTests
{
    private const string ModulesNamespace = "Payzo.Server.Modules.";

    private static readonly Architecture Server = new ArchLoader().LoadAssemblies(typeof(Program).Assembly).Build();

    /// <summary>Every module there is, so a new one is covered without touching this file.</summary>
    public static TheoryData<string> Modules => [.. Server.Types
        .Select(type => type.Namespace.FullName)
        .Where(name => name.StartsWith(ModulesNamespace, StringComparison.Ordinal))
        .Select(name => name[ModulesNamespace.Length..].Split('.')[0])
        .Distinct()];

    [Theory]
    [MemberData(nameof(Modules))]
    public void Nothing_reaches_inside_a_module(string module)
    {
        var name = $@"^Payzo\.Server\.Modules\.{module}";
        var inside = Types().That().ResideInNamespaceMatching($@"{name}(\.|$)")
            .And().DoNotResideInNamespaceMatching($@"{name}\.Contracts(\.|$)")
            .And().DoNotHaveName($"{module}Module"); // what the host uses to start the module

        Types().That().DoNotResideInNamespaceMatching($@"{name}(\.|$)")
            .Should().NotDependOnAny(inside)
            .Because($"only {module}.Contracts may be used from outside {module}")
            .Check(Server);
    }
}
