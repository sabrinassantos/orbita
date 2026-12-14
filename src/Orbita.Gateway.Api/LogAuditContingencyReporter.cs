using Orbita.Gateway.Core.Audit;

namespace Orbita.Gateway.Api;

/// <summary>
/// Registro de contingência da auditoria: log crítico com o marcador <c>audit_contingency</c>, só metadados. É a única fonte
/// para reconciliar o Pedido (a Liquidação e a linha falham juntas, então o custo também não entrou no gasto). O alerta real
/// vem com a change <c>gateway-observability</c>, que liga um contador a este marcador.
/// </summary>
internal sealed class LogAuditContingencyReporter(ILoggerFactory loggers) : IAuditContingencyReporter
{
    private readonly ILogger _log = loggers.CreateLogger("Orbita.Gateway.Audit");

    public void Report(AuditRecord r, Exception failure) =>
        _log.LogCritical(
            "audit_contingency request_id={RequestId} tenant_id={TenantId} team_id={TeamId} user_id={UserId} alias={Alias} tokens_in={TokensIn} tokens_out={TokensOut} cost_usd={CostUsd} status={Status} error_code={ErrorCode} failure={Failure}",
            r.RequestId, r.TenantId, r.TeamId, r.UserId, r.Alias, r.TokensIn, r.TokensOut, r.CostUsd, r.Status, r.ErrorCode, failure.GetType().Name);
}
