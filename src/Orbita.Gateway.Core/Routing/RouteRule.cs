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
