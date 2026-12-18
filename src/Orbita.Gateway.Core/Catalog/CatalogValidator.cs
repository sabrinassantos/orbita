namespace Orbita.Gateway.Core.Catalog;

/// <summary>Forma do Catálogo em configuração (<c>Orbita:Models</c>). Preço nulo = ausente (inválido).</summary>
public sealed class CatalogEntryOptions
{
    public string? Alias { get; set; }
    public string? Provider { get; set; }
    public string? UpstreamModel { get; set; }
    public decimal? InputPricePerMTok { get; set; }
    public decimal? OutputPricePerMTok { get; set; }
    public int? MaxInputTokens { get; set; }
    public string? PriceDate { get; set; }
    /// <summary>"a preencher": preço ainda não confirmado na página oficial do provedor.</summary>
    public bool PricePending { get; set; }
}

public sealed record CatalogValidationResult(IReadOnlyList<ModelDefinition> Models, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;
}

public static class CatalogValidator
{
    /// <summary>
    /// Valida o Catálogo na inicialização: provedor sem adaptador, preço ou MaxInputTokens ausentes e alias duplicado
    /// são erros. Preço "a preencher" só é aceito em desenvolvimento, com aviso.
    /// </summary>
    public static CatalogValidationResult Validate(
        IEnumerable<CatalogEntryOptions> entries, IReadOnlyCollection<string> registeredProviders, bool isDevelopment)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var models = new List<ModelDefinition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var e in entries)
        {
            var alias = e.Alias;
            if (string.IsNullOrWhiteSpace(alias)) { errors.Add("Há um modelo sem Alias no Catálogo."); continue; }
            if (!seen.Add(alias)) { errors.Add($"Alias '{alias}' duplicado no Catálogo."); continue; }

            CheckEntry(e, alias, registeredProviders, isDevelopment, errors, warnings);

            models.Add(new ModelDefinition(alias, e.Provider ?? "", e.UpstreamModel ?? "",
                e.InputPricePerMTok ?? 0, e.OutputPricePerMTok ?? 0, e.MaxInputTokens ?? 0, e.PriceDate, e.PricePending));
        }

        return new CatalogValidationResult(models, errors, warnings);
    }

    private static void CheckEntry(
        CatalogEntryOptions e, string alias, IReadOnlyCollection<string> registeredProviders, bool isDevelopment,
        List<string> errors, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(e.Provider) || !registeredProviders.Contains(e.Provider))
            errors.Add($"Alias '{alias}' aponta para o provedor '{e.Provider}', que não tem adaptador registrado.");
        if (string.IsNullOrWhiteSpace(e.UpstreamModel))
            errors.Add($"Alias '{alias}' sem modelo no provedor (UpstreamModel).");
        if (e.MaxInputTokens is null or <= 0)
            errors.Add($"Alias '{alias}' sem MaxInputTokens válido.");
        if (e.InputPricePerMTok is null || e.OutputPricePerMTok is null)
            errors.Add($"Alias '{alias}' sem preço de entrada e de saída.");

        if (!e.PricePending) return;
        if (isDevelopment) warnings.Add($"Alias '{alias}' com preço 'a preencher': o orçamento não bloqueia com preço zero.");
        else errors.Add($"Alias '{alias}' com preço 'a preencher' fora de desenvolvimento.");
    }
}
