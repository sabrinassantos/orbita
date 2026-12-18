using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Streaming fora do MVA: recusa logo depois da autenticação, antes de alias e Plano.</summary>
public sealed class StreamingStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken) =>
        Task.FromResult(context.Request.Stream ? CanonicalError.StreamingNotSupported() : null);
}
