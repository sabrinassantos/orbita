using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Passo do pipeline. Devolve <c>null</c> para seguir ou um erro canônico para interromper.</summary>
public interface IPipelineStep
{
    Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken);
}
