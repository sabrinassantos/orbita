using System.Diagnostics;
using System.Diagnostics.Metrics;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Telemetry;

/// <summary>Nomes dos rótulos de métrica. Conjunto fixo: <c>user_id</c> só no custo e <c>request_id</c> nunca.</summary>
public static class TelemetryLabels
{
    public const string Tenant = "tenant_id";
    public const string Team = "team_id";
    public const string Front = "frente";
    public const string Status = "status";
    public const string Direction = "direction";
    public const string User = "user_id";

    public const string DirectionInput = "input";
    public const string DirectionOutput = "output";

    public const string NoFront = "sem_frente";
    public const string NoTeam = "sem_equipe";

    /// <summary>Valor do alias pedido quando ele não é <c>orbita-auto</c> nem um alias do Catálogo (ou o Pedido caiu antes da Rota).</summary>
    public const string UnknownAlias = "desconhecido";
}

/// <summary>Nomes dos spans e dos atributos (só metadados; nunca conteúdo).</summary>
public static class TelemetrySpans
{
    public const string Request = "orbita.request";
    public const string ProviderCall = "orbita.provider_call";
    public const string Close = "orbita.close";

    public const string OutcomeTag = "orbita.outcome";
    /// <summary>Só o nome do tipo da exceção inesperada do Provedor; nunca a mensagem, que pode citar conteúdo do pedido.</summary>
    public const string ExceptionTypeTag = "orbita.exception_type";
    /// <summary>Tipo da exceção de uma tentativa que falhou ao gravar a auditoria (só o nome do tipo).</summary>
    public const string AuditFailureTag = "orbita.audit_failure";
    public const string OutcomeSettle = "settle";
    public const string OutcomeRelease = "release";
    public const string OutcomeAuditOnly = "audit_only";
}

/// <summary>O que identifica o autor do Pedido nas métricas: a trinca de rótulos que viaja junta (Tenant, Equipe, Frente).</summary>
public readonly record struct RequestLabels(string TenantId, string TeamId, string Frente)
{
    public TagList With(string key, object? value) => new()
    {
        { TelemetryLabels.Tenant, TenantId }, { TelemetryLabels.Team, TeamId }, { TelemetryLabels.Front, Frente }, { key, value },
    };
}

/// <summary>
/// Telemetria do Gateway com a BCL (<see cref="Meter"/> e <see cref="ActivitySource"/>): o <c>Core</c> não referencia o OpenTelemetry,
/// a <c>Api</c> escolhe o destino. Só metadados: nenhum rótulo ou atributo guarda prompt, resposta, valor mascarado, mensagem de erro
/// nem token. Rótulos de métrica: <c>tenant_id</c>, <c>team_id</c> e <c>frente</c>; <c>user_id</c> só no custo; <c>request_id</c> nunca.
/// </summary>
public static class OrbitaTelemetry
{
    public const string Name = "Orbita.Gateway";

    public static readonly ActivitySource Source = new(Name);
    private static readonly Meter Meter = new(Name);

    private static readonly Counter<long> Requests = Meter.CreateCounter<long>("orbita.gateway.requests", "{request}", "Pedidos fechados, por status.");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("orbita.gateway.request.duration", "s", "Duração do Pedido, do recebimento ao fechamento.");
    private static readonly Counter<long> Tokens = Meter.CreateCounter<long>("orbita.gateway.tokens", "{token}", "Tokens de entrada e de saída.");
    private static readonly Counter<double> Cost = Meter.CreateCounter<double>("orbita.gateway.cost", "USD", "Custo calculado pelo núcleo com os preços do Catálogo.");
    private static readonly Counter<long> ClientRetries = Meter.CreateCounter<long>("orbita.gateway.client_retries", "{request}", "Pedidos com x-stainless-retry-count maior que 0.");
    private static readonly Counter<long> AuditContingency = Meter.CreateCounter<long>("orbita.gateway.audit_contingency", "{request}", "Pedidos cuja linha de auditoria e Liquidação não foram gravadas.");

    public static Activity? StartProviderCall(string provider, string model)
    {
        var a = Source.StartActivity(TelemetrySpans.ProviderCall, ActivityKind.Internal);
        a?.SetTag("orbita.provider", provider);
        a?.SetTag("orbita.model", model);
        return a;
    }

    /// <summary>Grava as métricas do Pedido e descreve o span. Chamado depois do fechamento, com o erro final (pode ser <c>audit_unavailable</c>).</summary>
    public static void RecordRequest(RequestContext context, CanonicalError? error, TimeSpan elapsed, Activity? activity)
    {
        var status = AuditOutcome.Status(error);
        var labels = context.Labels();

        Requests.Add(1, labels.With(TelemetryLabels.Status, status));
        Duration.Record(Math.Max(0, elapsed.TotalSeconds), labels.With(TelemetryLabels.Status, status));

        if (context.Usage is { } usage)
        {
            Tokens.Add(usage.InputTokens, labels.With(TelemetryLabels.Direction, TelemetryLabels.DirectionInput));
            Tokens.Add(usage.OutputTokens, labels.With(TelemetryLabels.Direction, TelemetryLabels.DirectionOutput));
        }

        if (error is null && context.Cost is { } cost)
            Cost.Add((double)cost, labels.With(TelemetryLabels.User, context.Caller.Sub));

        if (activity is not null) Describe(activity, context, labels, status, error);
    }

    private static void Describe(Activity activity, RequestContext context, RequestLabels labels, string status, CanonicalError? error)
    {
        activity.SetTag("orbita.request_id", context.RequestId);
        activity.SetTag("orbita.tenant_id", labels.TenantId);
        activity.SetTag("orbita.team_id", context.User?.Team.Id.ToString());
        activity.SetTag("orbita.user_id", context.Caller.Sub);
        activity.SetTag("orbita.frente", labels.Frente);
        activity.SetTag("orbita.alias_requested", context.RequestedAlias ?? TelemetryLabels.UnknownAlias);
        activity.SetTag("orbita.alias_resolved", context.Route?.Alias);
        activity.SetTag("orbita.route_reason", context.Route?.Reason);
        activity.SetTag("orbita.status", status);
        if (error is null) return;
        activity.SetTag("orbita.error_code", error.Code);
        activity.SetStatus(ActivityStatusCode.Error, error.Code);
    }

    /// <summary>
    /// Conta o Pedido repetido pelo cliente. O valor de <c>x-stainless-retry-count</c> vem do cliente e nunca muda o resultado:
    /// só um inteiro maior que 0 conta; ausente, 0, negativo ou inválido são ignorados.
    /// </summary>
    public static void RecordClientRetry(string? retryCountHeader, string? frente)
    {
        if (!IsRetry(retryCountHeader)) return;
        ClientRetries.Add(1, new TagList { { TelemetryLabels.Front, frente ?? TelemetryLabels.NoFront } });
    }

    public static void RecordAuditContingency(string tenantId) =>
        AuditContingency.Add(1, new TagList { { TelemetryLabels.Tenant, tenantId } });

    private static bool IsRetry(string? value) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0;
}

public static class RequestContextTelemetry
{
    /// <summary>Tenant, Equipe e Frente do Pedido, com <c>sem_equipe</c> e <c>sem_frente</c> para o que ainda não se sabe.</summary>
    public static RequestLabels Labels(this RequestContext context) => new(
        context.Caller.TenantId,
        context.User?.Team.Id.ToString() ?? TelemetryLabels.NoTeam,
        context.Caller.Frente ?? TelemetryLabels.NoFront);
}
