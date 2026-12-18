using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Data.Persistence;

/// <summary>
/// Livro de Reservas no Postgres, sempre sob o RLS do tenant e dentro da transação do pedido (ADR-002).
/// A Reserva usa SQL cru: o LINQ não expressa <c>FOR UPDATE</c>, e o padrão "carregar, alterar, SaveChanges"
/// deixaria dois pedidos simultâneos passarem juntos pela checagem do Teto.
/// </summary>
public sealed class BudgetLedger(TenantScopedDbContextFactory factory, TimeProvider time) : IBudgetLedger
{
    public async Task<ReserveResult> ReserveAsync(ReserveRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var period = CurrentPeriod(now);

        await using var scope = await factory.BeginAsync(request.TenantId, cancellationToken);
        var db = scope.Db;

        // 1) Vazão, antes da trava: pedido barrado não segura a Equipe nem consome saldo.
        if (await CheckThroughputAsync(db, request, now, cancellationToken) is { } throttled)
            return new ReserveResult.Denied(throttled);

        // 2) Trava a linha da Equipe. Todo Usuário pertence a uma só Equipe, então isso serializa o Teto e a Cota.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM teams WHERE tenant_id = {request.TenantId} AND id = {request.TeamId} FOR UPDATE", cancellationToken);

        // 3) Saldo, já com as Reservas commitadas pelos pedidos que esperavam a trava.
        var sums = await ReadSumsAsync(db, request.TenantId, request.UserSub, request.TeamId, period, now, cancellationToken);
        var quota = new LimitUsage(sums.QuotaSpent, sums.QuotaReserved, request.QuotaLimit);
        var team = new LimitUsage(sums.TeamSpent, sums.TeamReserved, request.TeamCap);

        var evaluation = BudgetPolicy.Evaluate(quota, team, request.Amount, request.Budget, request.Blocking);
        if (evaluation.BlockedBy is { } blocked)
            return new ReserveResult.Denied(BudgetErrors.Exceeded(blocked));

        var id = await InsertReservationAsync(db, request, period, now, cancellationToken);
        await scope.CommitAsync(cancellationToken);

        return new ReserveResult.Accepted(new ReservationRef(request.TenantId, id), evaluation.Warning);
    }

    /// <summary>Rate limit e pedidos simultâneos do Usuário. Devolve o erro a responder, ou <c>null</c> se o Pedido pode seguir.</summary>
    private static async Task<CanonicalError?> CheckThroughputAsync(OrbitaDbContext db, ReserveRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var windowStart = now - request.Limits.RateWindow;
        var limits = (await db.Database.SqlQuery<LimitsRow>($"""
            SELECT COUNT(*) FILTER (WHERE created_at > {windowStart})::int AS "InWindow",
                   MIN(created_at) FILTER (WHERE created_at > {windowStart}) AS "Oldest",
                   COUNT(*) FILTER (WHERE state = 'open' AND expires_at > {now})::int AS "Open"
            FROM budget_reservations
            WHERE tenant_id = {request.TenantId} AND user_sub = {request.UserSub} AND created_at > {now - TimeSpan.FromDays(1)}
            """).ToListAsync(cancellationToken)).Single();

        if (limits.InWindow >= request.Limits.RequestsPerWindow)
        {
            var oldest = limits.Oldest ?? now;
            var wait = (int)Math.Ceiling((oldest + request.Limits.RateWindow - now).TotalSeconds);
            return CanonicalError.RateLimited(Math.Max(1, wait));
        }
        return limits.Open >= request.Limits.MaxConcurrent ? CanonicalError.ConcurrencyLimitExceeded() : null;
    }

    private static async Task<Guid> InsertReservationAsync(
        OrbitaDbContext db, ReserveRequest request, DateOnly period, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var expires = now + request.Budget.ReservationTtl;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO budget_reservations
              (tenant_id, id, request_id, team_id, user_sub, period, reserved_usd, state, created_at, expires_at)
            VALUES ({request.TenantId}, {id}, {request.RequestId}, {request.TeamId}, {request.UserSub}, {period}, {request.Amount}, 'open', {now}, {expires})
            """, cancellationToken);
        return id;
    }

    private static DateOnly CurrentPeriod(DateTimeOffset now) => DateOnly.FromDateTime(BudgetPeriod.Start(now).UtcDateTime);

    public Task SettleAsync(ReservationRef reservation, decimal costUsd, AuditRecord audit, CancellationToken cancellationToken) =>
        CloseReservationAsync(reservation, settledCost: costUsd, audit, cancellationToken);

    public Task ReleaseAsync(ReservationRef reservation, AuditRecord audit, CancellationToken cancellationToken) =>
        CloseReservationAsync(reservation, settledCost: null, audit, cancellationToken);

    /// <summary>Pedido sem Reserva (recusado, barrado ou malformado): só a linha de auditoria, sob o RLS do tenant.</summary>
    public async Task RecordAuditAsync(string tenantId, AuditRecord audit, CancellationToken cancellationToken)
    {
        await using var scope = await factory.BeginAsync(tenantId, cancellationToken);
        await InsertAuditAsync(scope.Db, audit, cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// A Liquidação (ou a liberação) e a linha de auditoria entram na mesma transação (ADR-004). Se o insert da auditoria falhar,
    /// a exceção desfaz também o UPDATE da Reserva.
    /// </summary>
    private async Task CloseReservationAsync(ReservationRef reservation, decimal? settledCost, AuditRecord audit, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var scope = await factory.BeginAsync(reservation.TenantId, cancellationToken);
        // Só Reserva em aberto: repetir não conta duas vezes, e liquidar depois de liberar não faz nada.
        // Liberar não grava custo (settled_usd nulo), como a constraint (state = 'settled') = (settled_usd IS NOT NULL) exige.
        var state = settledCost is null ? "released" : "settled";
        await scope.Db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE budget_reservations SET state = {state}, settled_usd = {settledCost}, settled_at = {now}
            WHERE tenant_id = {reservation.TenantId} AND id = {reservation.Id} AND state = 'open'
            """, cancellationToken);
        await InsertAuditAsync(scope.Db, audit, cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    private static Task<int> InsertAuditAsync(OrbitaDbContext db, AuditRecord a, CancellationToken cancellationToken)
    {
        // Só contagens por tipo; o tenant_id da linha é o da transação (o RLS recusa qualquer outro).
        var counts = JsonSerializer.Serialize(a.MaskedCounts);
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO audit_log
              (tenant_id, request_id, "timestamp", team_id, user_id, frente, alias, provider, upstream_model, route_reason,
               tokens_in, tokens_out, cost_usd, status, error_code, masked_counts)
            VALUES ({a.TenantId}, {a.RequestId}, {a.Timestamp}, {a.TeamId}, {a.UserId}, {a.Frente}, {a.Alias}, {a.Provider}, {a.UpstreamModel}, {a.RouteReason},
               {a.TokensIn}, {a.TokensOut}, {a.CostUsd}, {a.Status}, {a.ErrorCode}, CAST({counts} AS jsonb))
            """, cancellationToken);
    }

    public async Task<UsageSnapshot> GetUsageAsync(
        string tenantId, string userSub, Guid teamId, decimal quotaLimit, decimal teamCap, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var period = CurrentPeriod(now);
        await using var scope = await factory.BeginAsync(tenantId, cancellationToken);
        var sums = await ReadSumsAsync(scope.Db, tenantId, userSub, teamId, period, now, cancellationToken);
        return new UsageSnapshot(
            BudgetPeriod.Start(now), BudgetPeriod.End(now),
            new LimitUsage(sums.QuotaSpent, sums.QuotaReserved, quotaLimit),
            new LimitUsage(sums.TeamSpent, sums.TeamReserved, teamCap));
    }

    private static async Task<SumsRow> ReadSumsAsync(
        OrbitaDbContext db, string tenantId, string userSub, Guid teamId, DateOnly period, DateTimeOffset now, CancellationToken ct) =>
        (await db.Database.SqlQuery<SumsRow>($"""
            SELECT
              COALESCE(SUM(settled_usd)  FILTER (WHERE state = 'settled' AND user_sub = {userSub}), 0) AS "QuotaSpent",
              COALESCE(SUM(reserved_usd) FILTER (WHERE state = 'open' AND expires_at > {now} AND user_sub = {userSub}), 0) AS "QuotaReserved",
              COALESCE(SUM(settled_usd)  FILTER (WHERE state = 'settled' AND team_id = {teamId}), 0) AS "TeamSpent",
              COALESCE(SUM(reserved_usd) FILTER (WHERE state = 'open' AND expires_at > {now} AND team_id = {teamId}), 0) AS "TeamReserved"
            FROM budget_reservations
            WHERE tenant_id = {tenantId} AND period = {period} AND (team_id = {teamId} OR user_sub = {userSub})
            """).ToListAsync(ct)).Single();

    private sealed class LimitsRow
    {
        public int InWindow { get; set; }
        public DateTimeOffset? Oldest { get; set; }
        public int Open { get; set; }
    }

    private sealed class SumsRow
    {
        public decimal QuotaSpent { get; set; }
        public decimal QuotaReserved { get; set; }
        public decimal TeamSpent { get; set; }
        public decimal TeamReserved { get; set; }
    }
}
