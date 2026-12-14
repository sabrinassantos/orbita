using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Budget;

public enum BudgetLimit { Quota, TeamCap }

public static class BudgetLimitNames
{
    public static string Of(BudgetLimit limit) => limit == BudgetLimit.Quota ? "quota" : "team_cap";
}

/// <summary>Gasto liquidado e Reservas vigentes de um limite no mês, com o próprio limite (USD).</summary>
public sealed record LimitUsage(decimal Spent, decimal Reserved, decimal Limit)
{
    public decimal Committed => Spent + Reserved;
    public int Percent => Limit <= 0 ? 0 : (int)Math.Floor(Committed / Limit * 100m);
}

public sealed record BudgetWarning(BudgetLimit Limit, int Percent)
{
    public string HeaderValue => $"{BudgetLimitNames.Of(Limit)}={Percent}";
}

public sealed record BudgetEvaluation(BudgetLimit? BlockedBy, BudgetWarning? Warning);

/// <summary>Regras puras do aviso e do bloqueio. Não conhecem banco nem flag além do booleano recebido.</summary>
public static class BudgetPolicy
{
    /// <summary>
    /// Avalia a Reserva de <paramref name="amount"/> contra a Cota e o Teto. O comprometido conta a própria Reserva.
    /// Estourar é passar de <c>BlockPercent</c>; exatamente no limite cabe. Com os dois estourados, cita o Teto da equipe.
    /// </summary>
    public static BudgetEvaluation Evaluate(LimitUsage quota, LimitUsage team, decimal amount, BudgetOptions options, bool blocking)
    {
        var q = quota with { Reserved = quota.Reserved + amount };
        var t = team with { Reserved = team.Reserved + amount };

        bool Exceeds(LimitUsage u) => u.Committed * 100m > u.Limit * options.BlockPercent;
        BudgetLimit? exceeded = null;
        if (Exceeds(t)) exceeded = BudgetLimit.TeamCap;
        else if (Exceeds(q)) exceeded = BudgetLimit.Quota;
        if (exceeded is not null && blocking) return new BudgetEvaluation(exceeded, null);

        var (limit, percent) = t.Percent >= q.Percent ? (BudgetLimit.TeamCap, t.Percent) : (BudgetLimit.Quota, q.Percent);
        var warning = percent >= options.WarnPercent ? new BudgetWarning(limit, percent) : null;
        return new BudgetEvaluation(null, warning);
    }
}

public static class ReservationCalculator
{
    /// <summary>Entrada estimada × preço de entrada + <c>max_tokens</c> × preço de saída, pelos preços do Catálogo.</summary>
    public static decimal Amount(ModelDefinition model, int estimatedInputTokens, int maxOutputTokens) =>
        estimatedInputTokens * model.InputPricePerMTok / 1_000_000m + maxOutputTokens * model.OutputPricePerMTok / 1_000_000m;
}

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

/// <summary>
/// Costura do orçamento (implementada em <c>Orbita.Gateway.Data</c>, sob o RLS do tenant). Reservar confere rate limit,
/// pedidos simultâneos e orçamento, nessa ordem, e trava a Equipe para que o saldo seja exato sob concorrência.
/// </summary>
public interface IBudgetLedger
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

    Task<UsageSnapshot> GetUsageAsync(string tenantId, string userSub, Guid teamId, decimal quotaLimit, decimal teamCap, CancellationToken cancellationToken);
}

public static class BudgetPeriod
{
    public static DateTimeOffset Start(DateTimeOffset utcNow) => new(utcNow.Year, utcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
    public static DateTimeOffset End(DateTimeOffset utcNow) => Start(utcNow).AddMonths(1);
}
