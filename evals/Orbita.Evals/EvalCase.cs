using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orbita.Evals;

/// <summary>Um caso de qualidade: o que perguntar, com qual Alias de modelo e o que o juiz deve conferir.</summary>
public sealed record EvalCase(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("front")] string? Front,
    [property: JsonPropertyName("alias")] string Alias,
    [property: JsonPropertyName("system")] string? System,
    [property: JsonPropertyName("prompt")] string Prompt,
    [property: JsonPropertyName("rubric")] IReadOnlyList<string> Rubric,
    [property: JsonPropertyName("max_tokens")] int MaxTokens,
    [property: JsonPropertyName("must_contain")] IReadOnlyList<string>? MustContain = null,
    [property: JsonPropertyName("must_not_match")] IReadOnlyList<string>? MustNotMatch = null);

/// <summary>Configuração inválida da rodada (caso malformado, variável ausente): o runner sai com código 3.</summary>
public sealed class EvalConfigException(string message) : Exception(message);

/// <summary>Aliases do Catálogo do MVA, num só lugar.</summary>
public static class Aliases
{
    public const string Economico = "orbita-economico";
    public const string Premium = "orbita-premium";
}

public static class CaseLoader
{
    /// <summary>Aliases do Catálogo do MVA que um caso pode avaliar.</summary>
    public static readonly IReadOnlyList<string> CatalogAliases = [Aliases.Economico, Aliases.Premium];

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<EvalCase> Load(string directory, IReadOnlyCollection<string>? knownAliases = null)
    {
        if (!Directory.Exists(directory)) throw new EvalConfigException($"Diretório de casos não existe: {directory}");
        var files = Directory.GetFiles(directory, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
        if (files.Count == 0) throw new EvalConfigException($"Nenhum caso em {directory}.");

        return Parse(files.Select(f => (Path.GetFileName(f), File.ReadAllText(f))), knownAliases);
    }

    /// <summary>Valida o texto JSON de cada caso (nome do arquivo, conteúdo). Pura: sem disco.</summary>
    public static IReadOnlyList<EvalCase> Parse(IEnumerable<(string File, string Json)> sources, IReadOnlyCollection<string>? knownAliases = null)
    {
        var cases = new List<EvalCase>();
        foreach (var (file, json) in sources)
        {
            EvalCase? c;
            try { c = JsonSerializer.Deserialize<EvalCase>(json, Json); }
            catch (JsonException ex) { throw new EvalConfigException($"Caso inválido em {file}: {ex.Message}"); }
            cases.Add(Validate(c, file, knownAliases ?? CatalogAliases));
        }

        var duplicate = cases.GroupBy(c => c.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new EvalConfigException($"Caso com id repetido: {duplicate.Key}.");
        return cases;
    }

    private static EvalCase Validate(EvalCase? c, string file, IReadOnlyCollection<string> aliases)
    {
        if (c is null || string.IsNullOrWhiteSpace(c.Id)) throw new EvalConfigException($"Caso sem id em {file}.");
        if (string.IsNullOrWhiteSpace(c.Prompt)) throw new EvalConfigException($"Caso {c.Id}: prompt vazio.");
        if (c.Rubric is null || c.Rubric.Count == 0 || c.Rubric.Any(string.IsNullOrWhiteSpace))
            throw new EvalConfigException($"Caso {c.Id}: rubrica vazia.");
        if (!aliases.Contains(c.Alias)) throw new EvalConfigException($"Caso {c.Id}: alias desconhecido '{c.Alias}'.");
        if (c.MaxTokens <= 0) throw new EvalConfigException($"Caso {c.Id}: max_tokens deve ser positivo.");
        if (c.MustContain?.Any(string.IsNullOrEmpty) == true) throw new EvalConfigException($"Caso {c.Id}: must_contain tem valor vazio.");
        foreach (var pattern in c.MustNotMatch ?? [])
        {
            try { _ = new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)); }
            catch (ArgumentException) { throw new EvalConfigException($"Caso {c.Id}: must_not_match tem expressão inválida."); }
        }
        return c;
    }
}
