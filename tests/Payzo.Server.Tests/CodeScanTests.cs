using Microsoft.AspNetCore.Builder;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Payzo.Server.Tests;

/// <summary>
/// On every pull request, CodeQL follows what a person sends through the code, to find for example a
/// database question that it can change. As of CodeQL 2.27.7 it starts only at a lambda, and only if the
/// lambda is given to one of the methods in <see cref="Followed"/>. Behind any other endpoint it checks
/// nothing, and it doesn't say so.
/// </summary>
public sealed class CodeScanTests
{
    // Not MapPatch, MapMethods or MapFallback.
    private static readonly string[] Followed = ["Map", "MapGet", "MapPost", "MapPut", "MapDelete"];

    [Fact]
    public void Every_endpoint_is_written_so_that_CodeQL_checks_it()
    {
        using var server = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);

        (string Endpoint, bool IsChecked)[] endpoints =
        [
            .. from type in server.MainModule.GetTypes()
            from method in type.Methods
            where method.HasBody
            from call in method.Body.Instructions
            let map = call.Operand as MethodReference
            where map?.DeclaringType.Name == nameof(EndpointRouteBuilderExtensions)
            where map.Parameters is [.., { ParameterType.Name: nameof(Delegate) }]
            select ($"{type.FullName}.{method.Name} calls {map.Name}", Followed.Contains(map.Name) && GetsLambda(call)),
        ];

        string[] skipped = [.. endpoints.Where(endpoint => !endpoint.IsChecked).Select(endpoint => endpoint.Endpoint)];

        Assert.NotEmpty(endpoints);
        Assert.True(skipped is [], $"Write these handlers as a lambda, inside {string.Join(" or ", Followed)}:\n{string.Join('\n', skipped)}");
    }

    /// <summary>
    /// Whether the last thing before the call is making its lambda. The compiler turns a lambda into a
    /// method with "&gt;b__" in its name, and a method inside a method into one with "&gt;g__".
    /// </summary>
    private static bool GetsLambda(Instruction call)
    {
        // A lambda that uses nothing from around it is also kept, to make it only once.
        var made = call.Previous.OpCode == OpCodes.Stsfld ? call.Previous.Previous.Previous : call.Previous;
        return made.OpCode == OpCodes.Newobj
            && made.Previous.Operand is MethodReference handler
            && handler.Name.Contains(">b__", StringComparison.Ordinal);
    }
}
