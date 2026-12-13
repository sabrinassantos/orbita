namespace Orbita.Gateway.Core.Costing;

using Orbita.Gateway.Core.Catalog;

/// <summary>Tokens normalizados de um pedido.</summary>
public sealed record TokenUsage(long InputTokens, long OutputTokens);

/// <summary>O custo é sempre calculado pelo núcleo com os preços do Catálogo, nunca pelo adaptador.</summary>
public static class CostCalculator
{
    public static decimal Cost(ModelDefinition model, TokenUsage usage) =>
        usage.InputTokens * model.InputPricePerMTok / 1_000_000m +
        usage.OutputTokens * model.OutputPricePerMTok / 1_000_000m;
}
