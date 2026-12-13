namespace Orbita.Gateway.Core.Routing;

/// <summary>Configuração da Rota (<c>Orbita:Routing</c>). Os aliases de destino devem existir no Catálogo.</summary>
public sealed class RoutingOptions
{
    public const string Section = "Orbita:Routing";

    /// <summary>Alias reservado do núcleo que aciona a rota automática. Não é entrada do Catálogo.</summary>
    public string AutoAlias { get; set; } = "orbita-auto";
    public string EconomicAlias { get; set; } = "orbita-economico";
    public string PremiumAlias { get; set; } = "orbita-premium";

    /// <summary>Acima deste prompt estimado (em tokens), a rota automática vai para o premium.</summary>
    public int PromptTokenThreshold { get; set; } = 2000;

    /// <summary>Divisor do estimador: caracteres por token.</summary>
    public int CharsPerToken { get; set; } = 3;

    /// <summary>Erros de configuração; vazio quando válida. <paramref name="catalogAliases"/> são os aliases do Catálogo.</summary>
    public IReadOnlyList<string> Validate(IReadOnlyCollection<string> catalogAliases)
    {
        var errors = new List<string>();
        if (CharsPerToken < 1) errors.Add("Orbita:Routing:CharsPerToken deve ser maior ou igual a 1.");
        if (PromptTokenThreshold < 1) errors.Add("Orbita:Routing:PromptTokenThreshold deve ser maior ou igual a 1.");
        if (string.IsNullOrWhiteSpace(AutoAlias)) errors.Add("Orbita:Routing:AutoAlias é obrigatório.");
        foreach (var (name, alias) in new[] { ("EconomicAlias", EconomicAlias), ("PremiumAlias", PremiumAlias) })
        {
            if (string.IsNullOrWhiteSpace(alias) || !catalogAliases.Contains(alias))
                errors.Add($"Orbita:Routing:{name} ('{alias}') não existe no Catálogo.");
            else if (alias == AutoAlias)
                errors.Add($"Orbita:Routing:{name} não pode ser o alias reservado '{AutoAlias}'.");
        }
        if (catalogAliases.Contains(AutoAlias))
            errors.Add($"O alias '{AutoAlias}' é reservado ao núcleo e não pode estar no Catálogo.");
        return errors;
    }
}
