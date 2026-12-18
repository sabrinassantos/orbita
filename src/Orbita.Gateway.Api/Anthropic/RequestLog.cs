using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Masking;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Telemetry;

namespace Orbita.Gateway.Api.Anthropic;

/// <summary>Log estruturado do Pedido. Só metadados e contagens por tipo: nunca o conteúdo, o valor mascarado nem o token.</summary>
internal static class RequestLog
{
    // Um campo masked_<tipo> por tipo de MaskTypes.All, montado a partir da lista (um tipo novo entra sozinho).
#pragma warning disable CA2254 // o modelo é montado uma vez, na inicialização, a partir de constantes
    private static readonly string Template =
        "pedido request_id={RequestId} tenant_id={TenantId} team_id={TeamId} user_id={UserId} frente={Frente} alias={Alias} "
        + "route_alias={RouteAlias} route_reason={RouteReason} estimated_input_tokens={EstimatedInputTokens} reserved_usd={ReservedUsd} "
        + "cost_usd={CostUsd} budget_warning={BudgetWarning} audit_not_recorded={AuditNotRecorded}"
        + string.Concat(MaskTypes.All.Select(t => $" masked_{t}={{Masked_{t}}}"))
        + " audit_status={AuditStatus} status={Status} code={Code} limit={Limit}";

    /// <summary>Escreve o log do Pedido e o aviso de tokens de cache (cobrados pelo preço de entrada), cada um no seu nível.</summary>
    public static void Write(ILogger log, RequestContext context, CanonicalError? error)
    {
        WriteRequest(log, context, error);
        if (context.Usage is { CacheTokens: > 0 } usage)
            log.LogWarning("tokens de cache cobrados pelo preço de entrada request_id={RequestId} cache_tokens={CacheTokens}", context.RequestId, usage.CacheTokens);
    }

    private static void WriteRequest(ILogger log, RequestContext context, CanonicalError? error)
    {
        if (!log.IsEnabled(LogLevel.Information)) return;
        var args = new List<object?>
        {
            context.RequestId, context.Caller.TenantId, context.User?.Team.Id, context.Caller.Sub, context.Caller.Frente ?? "sem_frente",
            context.Model?.Alias ?? context.RequestedAlias ?? TelemetryLabels.UnknownAlias, context.Route?.Alias, context.Route?.Reason, context.EstimatedInputTokens,
            context.Budget?.ReservedUsd, context.Cost, context.Budget?.Warning?.HeaderValue, context.AuditNotRecorded,
        };
        args.AddRange(MaskTypes.All.Select(t => (object?)(context.Masking?.Counts.GetValueOrDefault(t) ?? 0)));
        // Quando a linha não foi gravada, o status da auditoria não pode dizer "ok" nem "erro": não há linha.
        args.Add(context.AuditNotRecorded ? "nao_gravada" : AuditOutcome.Status(error));
        args.Add(error?.Status ?? 200);
        args.Add(error?.Code ?? "ok");
        args.Add(error?.Limit);
        log.LogInformation(Template, args.ToArray());
    }
#pragma warning restore CA2254
}
