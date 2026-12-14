using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Telemetry;

namespace Orbita.Gateway.Api;

/// <summary>
/// Registro de contingência da auditoria: log crítico com o marcador <c>audit_contingency</c>, só metadados. É a única fonte
/// para reconciliar o Pedido (a Liquidação e a linha falham juntas, então o custo também não entrou no gasto). O alerta é o contador
/// <c>orbita.gateway.audit_contingency</c>, incrementado junto com este log (change <c>gateway-observability</c>).
/// </summary>
internal sealed class LogAuditContingencyReporter(ILoggerFactory loggers) : IAuditContingencyReporter
{
    private readonly ILogger _log = loggers.CreateLogger("Orbita.Gateway.Audit");

    public void Report(AuditRecord record, Exception failure)
    {
        OrbitaTelemetry.RecordAuditContingency(record.TenantId);
        if (!_log.IsEnabled(LogLevel.Critical)) return;
        _log.LogCritical(
            "audit_contingency request_id={RequestId} tenant_id={TenantId} team_id={TeamId} user_id={UserId} alias={Alias} tokens_in={TokensIn} tokens_out={TokensOut} cost_usd={CostUsd} status={Status} error_code={ErrorCode} failure={Failure}",
            record.RequestId, record.TenantId, record.TeamId, record.UserId, record.Alias, record.TokensIn, record.TokensOut, record.CostUsd, record.Status, record.ErrorCode, failure.GetType().Name);
    }
}
