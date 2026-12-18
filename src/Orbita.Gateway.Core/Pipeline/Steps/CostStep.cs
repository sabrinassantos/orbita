using Orbita.Gateway.Core.Costing;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Normaliza o uso reportado pelo Provedor e calcula o custo com os preços do Catálogo: o custo é sempre do núcleo, nunca do adaptador.</summary>
public sealed class CostStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var usage = UsageNormalizer.Normalize(context.Response!.Usage);
        context.Usage = usage;
        context.Cost = CostCalculator.Cost(context.Model!, usage);
        return Task.FromResult<CanonicalError?>(null);
    }
}
