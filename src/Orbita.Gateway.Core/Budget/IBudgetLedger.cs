using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Budget;

public sealed record ReservationRef(string TenantId, Guid Id);

public sealed record ReserveRequest(
    string TenantId, string RequestId, Guid TeamId, string UserSub, decimal Amount,
    decimal QuotaLimit, decimal TeamCap, bool Blocking,
    BudgetOptions Budget, LimitsOptions Limits);

public abstract record ReserveResult
{
    public sealed record Accepted(ReservationRef Reservation, BudgetWarning? Warning) : ReserveResult;
    public sealed record Denied(CanonicalError Error) : ReserveResult;
}

public sealed record UsageSnapshot(DateTimeOffset PeriodStart, DateTimeOffset PeriodEnd, LimitUsage Quota, LimitUsage TeamCap);

/// <summary>Consulta do consumo do mês (Cota e Teto da equipe), só leitura: serve ao medidor de <c>GET /v1/usage</c> e não depende das transações do Pedido.</summary>
public interface IUsageReader
{
    Task<UsageSnapshot> GetUsageAsync(string tenantId, string userSub, Guid teamId, decimal quotaLimit, decimal teamCap, CancellationToken cancellationToken);
}

/// <summary>
/// Costura do orçamento (implementada em <c>Orbita.Gateway.Data</c>, sob o RLS do tenant). Reservar confere rate limit,
/// pedidos simultâneos e orçamento, nessa ordem, e trava a Equipe para que o saldo seja exato sob concorrência.
/// Liquidar e liberar gravam a linha de auditoria na mesma transação (ADR-004): por isso a auditoria vive aqui e não em outra interface.
/// </summary>
public interface IBudgetLedger : IUsageReader
{
    Task<ReserveResult> ReserveAsync(ReserveRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Troca a Reserva pelo custo real e grava a linha de auditoria na mesma transação (ADR-004): ou as duas existem, ou nenhuma.
    /// Idempotente na Reserva: só atua sobre Reserva em aberto.
    /// </summary>
    Task SettleAsync(ReservationRef reservation, decimal costUsd, AuditRecord audit, CancellationToken cancellationToken);

    /// <summary>Libera a Reserva sem contar gasto e grava a linha de auditoria na mesma transação. Idempotente na Reserva.</summary>
    Task ReleaseAsync(ReservationRef reservation, AuditRecord audit, CancellationToken cancellationToken);

    /// <summary>Grava só a linha de auditoria, para o Pedido que não chegou a reservar (recusado, barrado ou malformado).</summary>
    Task RecordAuditAsync(string tenantId, AuditRecord audit, CancellationToken cancellationToken);
}
