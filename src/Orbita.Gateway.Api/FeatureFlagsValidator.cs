using Orbita.Gateway.Core.Features;

namespace Orbita.Gateway.Api;

/// <summary>
/// Confere a seção <c>FeatureManagement</c> na inicialização. Flag ausente viraria "desligada" (sem bloqueio,
/// sem mascaramento) sem ninguém decidir, então todo membro de <see cref="Feature"/> precisa ser booleano.
/// </summary>
public static class FeatureFlagsValidator
{
    public const string Section = "FeatureManagement";

    public static FeatureFlagsValidation Validate(IConfiguration config)
    {
        var problems = new List<string>();
        var entries = new List<string>();
        foreach (var feature in Enum.GetValues<Feature>())
        {
            var name = feature.ToString();
            var path = $"{Section}:{name}";
            var raw = config[path];
            if (raw is not null)
            {
                if (bool.TryParse(raw, out var value)) entries.Add($"{name}={value}");
                else problems.Add($"{name} (valor inválido, esperado true ou false)");
            }
            else if (config.GetSection(path).GetChildren().Any())
                problems.Add($"{name} (formato com filtros não suportado no MVA, esperado true ou false)");
            else
                problems.Add($"{name} (ausente)");
        }
        return new FeatureFlagsValidation(problems, entries);
    }
}

/// <summary>Problemas encontrados e os pares <c>nome=valor</c> das flags válidas (para o log de inicialização).</summary>
public sealed record FeatureFlagsValidation(IReadOnlyList<string> Problems, IReadOnlyList<string> Entries)
{
    public bool IsValid => Problems.Count == 0;
}
