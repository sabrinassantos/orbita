using Npgsql;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>
/// Tenant temporário com Plano, Equipe e Usuários próprios, para testes de orçamento com saldo controlado e sem
/// interferir na Ana e no Bruno (compartilhados pela suíte). Limpa tudo ao fim.
/// </summary>
public sealed class TempTenant : IAsyncDisposable
{
    public string Id { get; } = "tmp-" + Guid.NewGuid().ToString("N")[..10];
    public Guid Team { get; } = Guid.NewGuid();
    public Guid BasicPlan { get; } = Guid.NewGuid();
    public Guid PremiumPlan { get; } = Guid.NewGuid();
    private readonly List<string> _subs = [];

    public static async Task<TempTenant> CreateAsync(decimal teamCap, decimal quota, int users = 1)
    {
        var t = new TempTenant();
        await Exec(t.Id, FormattableString.Invariant($@"
            INSERT INTO tenants (id, name) VALUES ('{t.Id}', 'Temp');
            INSERT INTO plans (tenant_id, id, code, name, monthly_quota_usd, allowed_aliases) VALUES
              ('{t.Id}', '{t.BasicPlan}', 'basico', 'Básico', {quota}, ARRAY['orbita-economico']),
              ('{t.Id}', '{t.PremiumPlan}', 'premium', 'Premium', {quota}, ARRAY['orbita-economico','orbita-premium']);
            INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES ('{t.Id}', '{t.Team}', 'T', {teamCap});"));
        for (var i = 0; i < users; i++) await t.AddUserAsync();
        return t;
    }

    public IReadOnlyList<string> Subs => _subs;
    public string Sub(int i = 0) => _subs[i];

    public async Task<string> AddUserAsync(bool premium = true)
    {
        var sub = Guid.NewGuid().ToString();
        var plan = premium ? PremiumPlan : BasicPlan;
        await Exec(Id, $"INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES ('{sub}', '{Id}', '{Team}', '{plan}', 'U{_subs.Count}')");
        _subs.Add(sub);
        return sub;
    }

    public string Token(GatewayFactory f, int user = 0) => f.Issuer.Token(_subs[user], Id);

    /// <summary>Gasto já liquidado no mês de <paramref name="at"/> (cria a linha como o papel dono, sem passar pelo Gateway).</summary>
    public Task<Guid> SeedSpentAsync(string sub, decimal amount, DateTimeOffset at) =>
        SeedAsync(sub, amount, "settled", at, at.AddMinutes(5));

    /// <summary>Reserva em aberto, vigente ou vencida conforme <paramref name="expires"/>.</summary>
    public Task<Guid> SeedOpenAsync(string sub, decimal amount, DateTimeOffset created, DateTimeOffset expires) =>
        SeedAsync(sub, amount, "open", created, expires);

    private async Task<Guid> SeedAsync(string sub, decimal amount, string state, DateTimeOffset created, DateTimeOffset expires)
    {
        var period = new DateOnly(created.UtcDateTime.Year, created.UtcDateTime.Month, 1).ToString("yyyy-MM-dd");
        var settled = state == "settled" ? amount.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL";
        var id = Guid.NewGuid();
        await Exec(Id, FormattableString.Invariant($@"
            INSERT INTO budget_reservations (tenant_id, id, request_id, team_id, user_sub, period, reserved_usd, settled_usd, state, created_at, expires_at)
            VALUES ('{Id}', '{id}', 'seed_{Guid.NewGuid():N}', '{Team}', '{sub}', '{period}', {amount}, {settled}, '{state}',
                    '{created.UtcDateTime:O}', '{expires.UtcDateTime:O}')"));
        return id;
    }

    public Task<long> CountAsync(string where = "TRUE") =>
        ScalarAsync<long>($"SELECT COUNT(*) FROM budget_reservations WHERE tenant_id = '{Id}' AND {where}");

    public Task<T> ScalarAsync<T>(string sql) => Scalar<T>(Id, sql);

    public static async Task Exec(string tenant, string sql)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, tenant);
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }

    public static async Task<T> Scalar<T>(string tenant, string sql)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, tenant);
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        var value = await cmd.ExecuteScalarAsync();
        await tx.CommitAsync();
        return (T)Convert.ChangeType(value!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async ValueTask DisposeAsync()
    {
        await Exec(Id, $"DELETE FROM budget_reservations WHERE tenant_id = '{Id}'; DELETE FROM users WHERE tenant_id = '{Id}'; DELETE FROM teams WHERE tenant_id = '{Id}'; DELETE FROM plans WHERE tenant_id = '{Id}'");
        // A trilha de auditoria é imutável (nem o dono apaga): o Tenant que já tem linha nela fica, como a própria trilha exige.
        if (await ScalarAsync<long>($"SELECT COUNT(*) FROM audit_log WHERE tenant_id = '{Id}'") == 0)
            await Exec(Id, $"DELETE FROM tenants WHERE id = '{Id}'");
    }
}

/// <summary>
/// Preços do Catálogo de teste. Com entrada e saída a 1.000.000 USD por milhão de tokens, 1 token vale 1 USD:
/// a Reserva é <c>tokens estimados + max_tokens</c> em USD, e os saldos dos testes ficam em números redondos.
/// </summary>
public static class BudgetConfig
{
    public static Dictionary<string, string?> OneUsdPerOutputToken(Dictionary<string, string?>? more = null) => Build(0m, 1_000_000m, more);
    public static Dictionary<string, string?> OneUsdPerToken(Dictionary<string, string?>? more = null) => Build(1_000_000m, 1_000_000m, more);

    private static Dictionary<string, string?> Build(decimal input, decimal output, Dictionary<string, string?>? more)
    {
        var c = new Dictionary<string, string?>();
        foreach (var i in new[] { 0, 1 })
        {
            c[$"Orbita:Models:{i}:InputPricePerMTok"] = input.ToString(System.Globalization.CultureInfo.InvariantCulture);
            c[$"Orbita:Models:{i}:OutputPricePerMTok"] = output.ToString(System.Globalization.CultureInfo.InvariantCulture);
            c[$"Orbita:Models:{i}:PricePending"] = "false";
        }
        if (more is not null) foreach (var (k, v) in more) c[k] = v;
        return c;
    }

    public static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
}
