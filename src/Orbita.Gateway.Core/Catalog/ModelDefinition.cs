namespace Orbita.Gateway.Core.Catalog;

/// <summary>Alias de modelo da Órbita e o que há por trás dele. Global: igual para todos os tenants.</summary>
public sealed record ModelDefinition(
    string Alias,
    string Provider,
    string UpstreamModel,
    decimal InputPricePerMTok,
    decimal OutputPricePerMTok,
    int MaxInputTokens,
    string? PriceDate,
    bool PricePending);

/// <summary>Costura de leitura do Catálogo (hoje em configuração; no roadmap, em banco).</summary>
public interface ICatalogStore
{
    IReadOnlyList<ModelDefinition> All { get; }
    ModelDefinition? Find(string alias);
}

public sealed class InMemoryCatalogStore : ICatalogStore
{
    private readonly IReadOnlyList<ModelDefinition> _models;
    private readonly Dictionary<string, ModelDefinition> _byAlias = new(StringComparer.Ordinal);

    public InMemoryCatalogStore(IEnumerable<ModelDefinition> models)
    {
        _models = models.ToList();
        foreach (var model in _models) _byAlias.TryAdd(model.Alias, model);
    }

    public IReadOnlyList<ModelDefinition> All => _models;
    public ModelDefinition? Find(string alias) => _byAlias.GetValueOrDefault(alias);
}
