using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Routing;

/// <summary>Aplica ao contexto o que o <see cref="RouteResolver"/> decidiu: alias reconhecido, Rota e modelo. A regra está no resolvedor.</summary>
public sealed class RouteStep(ICatalogStore catalog, RoutingOptions options) : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var resolution = RouteResolver.Resolve(
            context.Request.Model!, context.Request.HasTools, context.EstimatedInputTokens ?? 0, context.User!.Plan.AllowedAliases, options, catalog);

        context.RequestedAlias = resolution.RecognizedAlias;
        context.Route = resolution.Decision;
        context.Model = resolution.Model;
        return Task.FromResult(resolution.Error);
    }
}
