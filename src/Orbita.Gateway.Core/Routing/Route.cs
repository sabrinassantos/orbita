using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Routing;

/// <summary>Motivos estáveis da Rota. Vão para headers, log e (change 4) auditoria; nunca contêm conteúdo.</summary>
public static class RouteReasons
{
    public const string ExplicitAlias = "alias_explicito";
    public const string Default = "padrao";
    public const string LongPrompt = "prompt_longo";
    public const string ToolUse = "uso_de_tools";
    public const string PremiumDeniedByPlan = "premium_negado_por_plano";
}

/// <summary>Resultado da Rota: o alias final, o motivo e o aviso (quando houve queda por Plano).</summary>
public sealed record RouteDecision(string Alias, string Reason, string? Warning = null);

/// <summary>Regra pura e determinística da rota automática: só sinais do próprio pedido.</summary>
public static class RouteRule
{
    public static (string Alias, string Reason) ChooseAuto(bool hasTools, int estimatedTokens, RoutingOptions options)
    {
        if (hasTools) return (options.PremiumAlias, RouteReasons.ToolUse);
        if (estimatedTokens > options.PromptTokenThreshold) return (options.PremiumAlias, RouteReasons.LongPrompt);
        return (options.EconomicAlias, RouteReasons.Default);
    }
}

/// <summary>Resolve o alias pedido (explícito ou <c>orbita-auto</c>), aplica o Plano e define a Rota.</summary>
public sealed class RouteStep(ICatalogStore catalog, RoutingOptions options) : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var requested = context.Request.Model!;
        var estimate = TokenEstimator.Estimate(context.Request.Messages, options.CharsPerToken);
        context.EstimatedInputTokens = estimate;
        var allowed = context.User!.Plan.AllowedAliases;

        RouteDecision decision;
        if (requested == options.AutoAlias)
        {
            context.RequestedAlias = requested;
            var (alias, reason) = RouteRule.ChooseAuto(context.Request.HasTools, estimate, options);
            decision = alias == options.PremiumAlias && !allowed.Contains(alias)
                ? new RouteDecision(options.EconomicAlias, RouteReasons.PremiumDeniedByPlan, RouteReasons.PremiumDeniedByPlan)
                : new RouteDecision(alias, reason);
        }
        else
        {
            if (catalog.Find(requested) is null) return Task.FromResult<CanonicalError?>(CanonicalError.UnknownModel(requested));
            context.RequestedAlias = requested;
            decision = new RouteDecision(requested, RouteReasons.ExplicitAlias);
        }

        if (!allowed.Contains(decision.Alias))
            return Task.FromResult<CanonicalError?>(CanonicalError.AliasNotAllowed(decision.Alias));

        context.Model = catalog.Find(decision.Alias);
        context.Route = decision;
        return Task.FromResult<CanonicalError?>(context.Model is null ? CanonicalError.UnknownModel(decision.Alias) : null);
    }
}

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
