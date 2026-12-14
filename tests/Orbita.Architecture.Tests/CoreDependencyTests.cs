using System.Reflection;
using NetArchTest.Rules;
using Orbita.Gateway.Core;

namespace Orbita.Architecture.Tests;

public class CoreDependencyTests
{
    private static readonly Assembly CoreAssembly = typeof(CoreMarker).Assembly;

    private static readonly string[] Forbidden =
    [
        "Anthropic",
        "OpenAI",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "Microsoft.FeatureManagement",
        "OpenTelemetry",
        "Orbita.Providers",
        "Orbita.Gateway.Data",
        "Orbita.Gateway.Api",
    ];

    [Fact]
    public void Core_does_not_depend_on_providers_ef_core_or_npgsql()
    {
        var result = Types.InAssembly(CoreAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(Forbidden)
            .GetResult();

        Assert.True(result.IsSuccessful,
            "Tipos do Core com dependência proibida: " +
            string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Core_assembly_references_no_forbidden_assembly()
    {
        var referenced = CoreAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => Forbidden.Any(f => n.StartsWith(f, StringComparison.Ordinal)))
            .ToList();

        Assert.Empty(referenced);
    }
}
