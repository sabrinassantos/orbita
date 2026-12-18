using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Routing;

/// <summary>Recusa cedo o prompt acima do <c>MaxInputTokens</c> do alias final, antes de qualquer gasto.</summary>
public sealed class InputSizeStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var max = context.Model!.MaxInputTokens;
        var estimate = context.EstimatedInputTokens ?? 0;
        return Task.FromResult(estimate > max ? CanonicalError.ContextTooLarge(estimate, max) : null);
    }
}
