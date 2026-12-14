using System.Reflection;
using System.Runtime.CompilerServices;
using Orbita.Gateway.Api;
using Orbita.Gateway.Core;
using Orbita.Gateway.Data.Persistence;

namespace Orbita.Architecture.Tests;

/// <summary>
/// O Gateway não guarda estado em memória entre pedidos (AGENTS.md; spec <c>architecture-rules</c>): sem campo estático mutável,
/// sem coleção concorrente e sem <c>MemoryCache</c> em <c>Core</c>, <c>Data</c> e <c>Api</c>.
/// </summary>
public class StatelessnessTests
{
    private static readonly Assembly[] GatewayAssemblies =
    [
        typeof(CoreMarker).Assembly,
        typeof(Program).Assembly,
        typeof(OrbitaDbContext).Assembly,
    ];

    private static readonly string[] StateTypes =
    [
        "System.Collections.Concurrent.ConcurrentDictionary",
        "System.Collections.Concurrent.ConcurrentQueue",
        "System.Collections.Concurrent.ConcurrentBag",
        "System.Collections.Concurrent.ConcurrentStack",
        "Microsoft.Extensions.Caching.Memory.MemoryCache",
        "Microsoft.Extensions.Caching.Memory.IMemoryCache",
    ];

    private const BindingFlags AllFields = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>Os tipos de telemetria (BCL) são estáticos de propósito: não são estado do pedido.</summary>
    private static bool IsTelemetry(Type t) => t.FullName is "System.Diagnostics.Metrics.Meter" or "System.Diagnostics.ActivitySource";

    private static bool IsTelemetryInstrument(Type t) =>
        IsTelemetry(t) || (t.Namespace == "System.Diagnostics.Metrics" && t.Name.StartsWith("Instrument", StringComparison.Ordinal))
        || (t.BaseType is { } b && b.Namespace == "System.Diagnostics.Metrics" && b.Name.StartsWith("Instrument", StringComparison.Ordinal));

    private static bool IsStateType(Type t) =>
        StateTypes.Any(n => (t.IsGenericType ? t.GetGenericTypeDefinition().FullName! : t.FullName!).StartsWith(n, StringComparison.Ordinal));

    /// <summary>Campos que violam a regra, no formato <c>Tipo.campo (motivo)</c>.</summary>
    public static IReadOnlyList<string> Violations(IEnumerable<Assembly> assemblies)
    {
        var found = new List<string>();
        foreach (var assembly in assemblies)
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).ToArray()!; }

            foreach (var type in types)
            {
                if (type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)) continue;
                foreach (var field in type.GetFields(AllFields))
                {
                    if (field.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || field.IsLiteral) continue;

                    var where = $"{type.FullName}.{field.Name}";
                    if (IsStateType(field.FieldType)) found.Add($"{where} (coleção concorrente ou cache em memória)");
                    else if (field.IsStatic && !field.IsInitOnly && !IsTelemetryInstrument(field.FieldType)) found.Add($"{where} (campo estático mutável)");
                }
            }
        }
        return found;
    }

    [Fact]
    public void Core_data_and_api_hold_no_in_memory_state()
    {
        var violations = Violations(GatewayAssemblies);

        Assert.True(violations.Count == 0, "Estado em memória entre pedidos:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void The_rule_does_catch_a_violation_and_lets_legitimate_state_pass()
    {
        var found = Violations([typeof(StatelessnessTests).Assembly]);

        Assert.Contains(found, v => v.Contains(nameof(Violating) + "." + "_count") && v.Contains("estático mutável"));
        Assert.Contains(found, v => v.Contains(nameof(Violating) + "." + "_cache") && v.Contains("coleção concorrente"));
        Assert.Contains(found, v => v.Contains(nameof(Violating) + "." + "_memory"));
        Assert.DoesNotContain(found, v => v.Contains(nameof(Legitimate)));
    }

    // ---- fixtures: só existem para provar que a regra detecta (e não acusa o que é legítimo) ----

#pragma warning disable CS0414, CS0169, IDE0051, S1144, S2223, S1170, S3459
    private sealed class Violating
    {
        private static int _count;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _cache = new();
        private readonly Microsoft.Extensions.Caching.Memory.MemoryCache _memory = new(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
    }

    private sealed class Legitimate
    {
#pragma warning disable SYSLIB1045 // Fixture: o teste precisa de um Regex estático legítimo, não de um gerado.
        private static readonly System.Text.RegularExpressions.Regex Pattern = new("x");
#pragma warning restore SYSLIB1045
        private static readonly System.Diagnostics.Metrics.Meter Meter = new("legitimo");
        private static readonly System.Diagnostics.ActivitySource Source = new("legitimo");
        private const int Max = 3;
        private int _perRequest;
    }
#pragma warning restore CS0414, CS0169, IDE0051, S1144, S2223, S1170, S3459
}
