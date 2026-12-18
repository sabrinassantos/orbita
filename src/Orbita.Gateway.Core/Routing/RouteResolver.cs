using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Routing;

/// <summary>
/// O que a resolução da Rota devolve. <see cref="RecognizedAlias"/> só vem preenchido para um alias reconhecido (nunca o texto cru do
/// cliente). <see cref="Decision"/> fica nula quando a Rota nem chegou a ser definida (alias desconhecido ou fora do Plano).
/// </summary>
public sealed record RouteResolution(string? RecognizedAlias, RouteDecision? Decision, ModelDefinition? Model, CanonicalError? Error);

/// <summary>Resolve o alias pedido (explícito ou <c>orbita-auto</c>), aplica o Plano e consulta o Catálogo. Função pura: sem contexto, sem I/O.</summary>
public static class RouteResolver
{
    public static RouteResolution Resolve(
        string requested, bool hasTools, int estimatedTokens, IReadOnlyCollection<string> allowed, RoutingOptions options, ICatalogStore catalog)
    {
        RouteDecision decision;
        if (requested == options.AutoAlias)
        {
            var (alias, reason) = RouteRule.ChooseAuto(hasTools, estimatedTokens, options);
            decision = alias == options.PremiumAlias && !allowed.Contains(alias)
                ? new RouteDecision(options.EconomicAlias, RouteReasons.PremiumDeniedByPlan, RouteReasons.PremiumDeniedByPlan)
                : new RouteDecision(alias, reason);
        }
        else
        {
            if (catalog.Find(requested) is null) return new RouteResolution(null, null, null, CanonicalError.UnknownModel(requested));
            decision = new RouteDecision(requested, RouteReasons.ExplicitAlias);
        }

        if (!allowed.Contains(decision.Alias))
            return new RouteResolution(requested, null, null, CanonicalError.AliasNotAllowed(decision.Alias));

        var model = catalog.Find(decision.Alias);
        return new RouteResolution(requested, decision, model, model is null ? CanonicalError.UnknownModel(decision.Alias) : null);
    }
}
