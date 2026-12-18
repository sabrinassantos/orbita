using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Routing;

/// <summary>
/// Estima os tokens de entrada do texto já mascarado. É o estimador único do núcleo: a Rota, o <c>MaxInputTokens</c> (<see cref="InputSizeStep"/>)
/// e a Reserva leem o mesmo valor. Por isso roda depois do Mascaramento e antes da Rota.
/// </summary>
public sealed class EstimateTokensStep(RoutingOptions options) : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        context.EstimatedInputTokens = TokenEstimator.Estimate(context.Request.Messages, options.CharsPerToken);
        return Task.FromResult<CanonicalError?>(null);
    }
}
