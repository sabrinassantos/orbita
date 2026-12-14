using System.Diagnostics;
using System.Diagnostics.Metrics;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Telemetry;

/// <summary>
/// Telemetria do Gateway com a BCL (<see cref="Meter"/> e <see cref="ActivitySource"/>): o <c>Core</c> não referencia o OpenTelemetry,
/// a <c>Api</c> escolhe o destino. Só metadados: nenhum rótulo ou atributo guarda prompt, resposta, valor mascarado, mensagem de erro
/// nem token. Rótulos de métrica: <c>tenant_id</c>, <c>team_id</c> e <c>frente</c>; <c>user_id</c> só no custo; <c>request_id</c> nunca.
/// </summary>
public static class OrbitaTelemetry
{
    public const string Name = "Orbita.Gateway";
    public const string NoFront = "sem_frente";
    public const string NoTeam = "sem_equipe";

    public static readonly ActivitySource Source = new(Name);
    private static readonly Meter Meter = new(Name);

    private static readonly Counter<long> Requests = Meter.CreateCounter<long>("orbita.gateway.requests", "{request}", "Pedidos fechados, por status.");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("orbita.gateway.request.duration", "s", "Duração do Pedido, do recebimento ao fechamento.");
    private static readonly Counter<long> Tokens = Meter.CreateCounter<long>("orbita.gateway.tokens", "{token}", "Tokens de entrada e de saída.");
    private static readonly Counter<double> Cost = Meter.CreateCounter<double>("orbita.gateway.cost", "USD", "Custo calculado pelo núcleo com os preços do Catálogo.");
    private static readonly Counter<long> ClientRetries = Meter.CreateCounter<long>("orbita.gateway.client_retries", "{request}", "Pedidos com x-stainless-retry-count maior que 0.");
    private static readonly Counter<long> AuditContingency = Meter.CreateCounter<long>("orbita.gateway.audit_contingency", "{request}", "Pedidos cuja linha de auditoria e Liquidação não foram gravadas.");

    /// <summary>Abre o span do Pedido (filho do span HTTP, se houver). Devolve <c>null</c> sem listener.</summary>
    public static Activity? StartRequest() => Source.StartActivity("orbita.request", ActivityKind.Internal);

    public static Activity? StartProviderCall(string provider, string model)
    {
        var a = Source.StartActivity("orbita.provider_call", ActivityKind.Internal);
        a?.SetTag("orbita.provider", provider);
        a?.SetTag("orbita.model", model);
        return a;
    }

    public static Activity? StartClose() => Source.StartActivity("orbita.close", ActivityKind.Internal);

    /// <summary>Grava as métricas do Pedido e fecha o span. Chamado depois do fechamento, com o erro final (pode ser <c>audit_unavailable</c>).</summary>
    public static void RecordRequest(RequestContext context, CanonicalError? error, TimeSpan elapsed, Activity? activity)
    {
        var status = AuditOutcome.Status(error);
        var tenant = context.Caller.TenantId;
        var team = context.User?.Team.Id.ToString() ?? NoTeam;
        var front = context.Caller.Frente ?? NoFront;

        Requests.Add(1, Tag(tenant, team, front, ("status", status)));
        Duration.Record(Math.Max(0, elapsed.TotalSeconds), Tag(tenant, team, front, ("status", status)));

        if (context.Usage is { } usage)
        {
            Tokens.Add(usage.InputTokens, Tag(tenant, team, front, ("direction", "input")));
            Tokens.Add(usage.OutputTokens, Tag(tenant, team, front, ("direction", "output")));
        }

        if (error is null && context.Cost is { } cost)
            Cost.Add((double)cost, Tag(tenant, team, front, ("user_id", context.Caller.Sub)));

        if (activity is null) return;
        activity.SetTag("orbita.request_id", context.RequestId);
        activity.SetTag("orbita.tenant_id", tenant);
        activity.SetTag("orbita.team_id", context.User?.Team.Id.ToString());
        activity.SetTag("orbita.user_id", context.Caller.Sub);
        activity.SetTag("orbita.frente", front);
        activity.SetTag("orbita.alias_requested", context.Request.Model);
        activity.SetTag("orbita.alias_resolved", context.Route?.Alias);
        activity.SetTag("orbita.route_reason", context.Route?.Reason);
        activity.SetTag("orbita.status", status);
        if (error is not null)
        {
            activity.SetTag("orbita.error_code", error.Code);
            activity.SetStatus(ActivityStatusCode.Error, error.Code);
        }
    }

    public static void RecordClientRetry(string? frente) =>
        ClientRetries.Add(1, new TagList { { "frente", frente ?? NoFront } });

    public static void RecordAuditContingency(string tenantId) =>
        AuditContingency.Add(1, new TagList { { "tenant_id", tenantId } });

    /// <summary>Lê o valor de <c>x-stainless-retry-count</c>: só inteiro maior que 0 conta; ausente, 0 ou inválido são ignorados.</summary>
    public static bool IsRetry(string? headerValue) => int.TryParse(headerValue, out var n) && n > 0;

    private static TagList Tag(string tenant, string team, string front, (string Key, object? Value) extra) => new()
    {
        { "tenant_id", tenant }, { "team_id", team }, { "frente", front }, { extra.Key, extra.Value },
    };
}
