using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Payzo.Server.Tests;

/// <summary>Looks through the whole server for who does something. So a rule about that holds for code that nobody has written yet.</summary>
internal static class ServerCode
{
    /// <summary>The types that have such an instruction, by name. Migrations aren't among them.</summary>
    public static string[] TypesThat(Func<MethodDefinition, Instruction, bool> does)
    {
        using var server = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);
        return
        [
            .. (from type in server.MainModule.GetTypes()
                where !type.Namespace.EndsWith(".Migrations", StringComparison.Ordinal)
                from method in type.Methods
                where method.HasBody && method.Body.Instructions.Any(instruction => does(method, instruction))
                select Outermost(type).Name).Distinct().Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>Who makes one, with <c>new</c>, or with <c>with</c> from another one.</summary>
    public static string[] MakersOf<T>() => TypesThat((method, instruction) =>
        instruction.Operand is MethodReference called && called.DeclaringType.FullName == typeof(T).FullName
        && ((instruction.OpCode == OpCodes.Newobj && !method.Name.StartsWith("<Clone>", StringComparison.Ordinal)) || called.Name == "<Clone>$"));

    /// <summary>Who calls a method of this type with this name.</summary>
    public static string[] CallersOf(Type type, string name) =>
        TypesThat((_, instruction) => instruction.Operand is MethodReference called && called.DeclaringType.FullName == type.FullName && called.Name == name);

    /// <summary>Who uses anything of these libraries.</summary>
    public static string[] UsersOf(params string[] libraries) =>
        TypesThat((_, instruction) => instruction.Operand is MemberReference used && libraries.Contains(((used as TypeReference ?? used.DeclaringType)?.Scope as AssemblyNameReference)?.Name));

    /// <summary>The compiler puts an async method into a type of its own, inside of the one that has it.</summary>
    private static TypeDefinition Outermost(TypeDefinition type) => type.DeclaringType is { } outer ? Outermost(outer) : type;
}
