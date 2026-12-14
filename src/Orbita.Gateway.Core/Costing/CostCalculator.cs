namespace Orbita.Gateway.Core.Costing;

using Orbita.Gateway.Core.Catalog;

/// <summary>Tokens normalizados de um pedido.</summary>
/// <param name="CacheTokens">Tokens de cache devolvidos pelo Provedor. Sem preço próprio no MVA: cobram pelo preço de entrada.</param>
public sealed record TokenUsage(long InputTokens, long OutputTokens, long CacheTokens = 0);

/// <summary>O custo é sempre calculado pelo núcleo com os preços do Catálogo, nunca pelo adaptador.</summary>
public static class CostCalculator
{
    public static decimal Cost(ModelDefinition model, TokenUsage usage) =>
        (usage.InputTokens + usage.CacheTokens) * model.InputPricePerMTok / 1_000_000m +
        usage.OutputTokens * model.OutputPricePerMTok / 1_000_000m;
}
