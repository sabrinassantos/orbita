using Npgsql;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Db;

/// <summary>
/// Regra "toda tabela tem <c>tenant_id</c> e RLS" (AGENTS.md, ADR-002; spec <c>architecture-rules</c>), conferida no Postgres real:
/// uma migration futura que crie tabela sem RLS faz este teste falhar.
/// </summary>
public class RlsCoverageTests
{
    /// <summary>Tabelas fora da regra: o próprio <c>tenants</c> (a raiz) e o histórico do Flyway.</summary>
    private static readonly string[] Exempt = ["tenants", "flyway_schema_history"];

    /// <summary>Descreve cada tabela do esquema <c>public</c> que descumpre a regra.</summary>
    private static async Task<List<string>> ViolationsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null)
    {
        await using var cmd = new NpgsqlCommand(
            @"SELECT c.relname,
                     c.relrowsecurity,
                     c.relforcerowsecurity,
                     EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped),
                     (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid)
              FROM pg_class c
              JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p') AND NOT c.relispartition
              ORDER BY c.relname", conn, tx);

        var found = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var table = r.GetString(0);
            if (Exempt.Contains(table)) continue;

            var problems = new List<string>();
            if (!r.GetBoolean(3)) problems.Add("sem coluna tenant_id");
            if (!r.GetBoolean(1)) problems.Add("RLS não habilitado");
            if (!r.GetBoolean(2)) problems.Add("RLS não forçado (FORCE ROW LEVEL SECURITY)");
            if (r.GetInt64(4) == 0) problems.Add("sem política");
            if (problems.Count > 0) found.Add($"{table}: {string.Join(", ", problems)}");
        }
        return found;
    }

    [Fact]
    public async Task Every_table_except_the_exempt_ones_has_tenant_id_and_forced_rls_with_a_policy()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);

        var violations = await ViolationsAsync(conn);

        Assert.True(violations.Count == 0, "Tabelas fora da regra de RLS:\n" + string.Join("\n", violations));
    }

    [Fact]
    public async Task The_rule_lists_the_tables_it_checks_so_it_cannot_pass_by_checking_nothing()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using var cmd = new NpgsqlCommand(
            @"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p') AND NOT c.relispartition AND c.relname <> ALL(@exempt)", conn);
        cmd.Parameters.AddWithValue("exempt", Exempt);

        Assert.True((long)(await cmd.ExecuteScalarAsync())! >= 5, "esperava ao menos as tabelas de tenancy, orçamento e auditoria");
    }

    [Fact]
    public async Task A_table_created_without_rls_is_reported_and_nothing_is_persisted()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();

        await using (var ddl = new NpgsqlCommand(
            @"CREATE TABLE zz_rls_probe_sem_rls (tenant_id text NOT NULL);
              CREATE TABLE zz_rls_probe_sem_tenant (id int);
              CREATE TABLE zz_rls_probe_sem_force (tenant_id text NOT NULL);
              ALTER TABLE zz_rls_probe_sem_force ENABLE ROW LEVEL SECURITY;", conn, tx))
            await ddl.ExecuteNonQueryAsync();

        var violations = await ViolationsAsync(conn, tx);

        Assert.Contains(violations, v => v.StartsWith("zz_rls_probe_sem_rls:") && v.Contains("RLS não habilitado"));
        Assert.Contains(violations, v => v.StartsWith("zz_rls_probe_sem_tenant:") && v.Contains("sem coluna tenant_id"));
        Assert.Contains(violations, v => v.StartsWith("zz_rls_probe_sem_force:") && v.Contains("não forçado"));

        await tx.RollbackAsync();
        await using var after = await TestDb.OpenAsync(TestDb.AppConnectionString);
        Assert.DoesNotContain(await ViolationsAsync(after), v => v.StartsWith("zz_rls_probe"));
    }

    [Fact]
    public async Task The_exemptions_are_exactly_tenants_and_the_flyway_history()
    {
        Assert.Equal(["flyway_schema_history", "tenants"], Exempt.OrderBy(x => x).ToArray());

        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        // `tenants` tem RLS próprio (ADR-002), só não tem a coluna tenant_id: a regra de RLS dele já é do RlsTests.
        await using var cmd = new NpgsqlCommand("SELECT relrowsecurity AND relforcerowsecurity FROM pg_class WHERE oid = to_regclass('public.tenants')", conn);
        Assert.True((bool)(await cmd.ExecuteScalarAsync())!);
    }
}
