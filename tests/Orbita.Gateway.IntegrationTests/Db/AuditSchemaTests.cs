using Npgsql;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Db;

/// <summary>ADR-004: a trilha é imutável para a aplicação por privilégio, política de RLS e gatilho; o RLS isola os Tenants.</summary>
public class AuditSchemaTests
{
    private static async Task InsertAsOwnerAsync(string tenant, string requestId)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, tenant);
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO audit_log (tenant_id, request_id, \"timestamp\", status) VALUES (@t, @r, now(), 'ok')", conn, tx);
        cmd.Parameters.AddWithValue("t", tenant);
        cmd.Parameters.AddWithValue("r", requestId);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }

    private static async Task<string> AppExecAsync(string tenant, string sql, bool setTenant = true)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        if (setTenant) await TestDb.SetTenantAsync(conn, tx, tenant);
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await tx.RollbackAsync();
        return ex.SqlState!;
    }

    [Theory]
    [InlineData("UPDATE audit_log SET status = 'erro'")]
    [InlineData("DELETE FROM audit_log")]
    [InlineData("TRUNCATE audit_log")]
    public async Task The_application_role_cannot_update_delete_or_truncate(string sql)
    {
        await InsertAsOwnerAsync("vertice", "req_schema_" + Guid.NewGuid().ToString("N"));

        var state = await AppExecAsync("vertice", sql);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, state);
    }

    [Fact]
    public async Task The_application_role_cannot_grant_itself_more_privileges()
    {
        // Quem não é dono não concede privilégio: o Postgres só avisa ("no privileges were granted"), e o privilégio continua ausente.
        await using (var conn = await TestDb.OpenAsync(TestDb.AppConnectionString))
        await using (var cmd = new NpgsqlCommand("GRANT UPDATE, DELETE, TRUNCATE ON audit_log TO orbita_app", conn))
            await cmd.ExecuteNonQueryAsync();

        await using var owner = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        Assert.Equal(0, await TestDb.ScalarLongAsync(owner,
            "SELECT COUNT(*) FROM unnest(ARRAY['UPDATE','DELETE','TRUNCATE']) p WHERE has_table_privilege('orbita_app', 'audit_log', p)"));
    }

    [Theory]
    [InlineData("UPDATE audit_log SET status = 'erro'")]
    [InlineData("DELETE FROM audit_log")]
    [InlineData("TRUNCATE audit_log")]
    public async Task The_owner_is_also_blocked_by_the_triggers(string sql)
    {
        await InsertAsOwnerAsync("vertice", "req_schema_" + Guid.NewGuid().ToString("N"));

        var ex = await TestDb.AssertRejectedAsync("vertice", sql);

        Assert.Contains("audit_log é imutável", ex.MessageText);
    }

    [Fact]
    public async Task The_application_can_insert_and_read_its_own_tenant_but_not_write_another()
    {
        var id = "req_schema_" + Guid.NewGuid().ToString("N");
        await using (var conn = await TestDb.OpenAsync(TestDb.AppConnectionString))
        {
            await using var tx = await conn.BeginTransactionAsync();
            await TestDb.SetTenantAsync(conn, tx, "vertice");
            await using var ok = new NpgsqlCommand("INSERT INTO audit_log (tenant_id, request_id, \"timestamp\", status) VALUES ('vertice', @r, now(), 'ok')", conn, tx);
            ok.Parameters.AddWithValue("r", id);
            await ok.ExecuteNonQueryAsync();
            Assert.Equal(1, await TestDb.ScalarLongAsync(conn, $"SELECT COUNT(*) FROM audit_log WHERE request_id = '{id}'", tx));
            await tx.CommitAsync();
        }

        var state = await AppExecAsync("vertice",
            "INSERT INTO audit_log (tenant_id, request_id, \"timestamp\", status) VALUES ('acme', 'req_cross', now(), 'ok')");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, state); // violação de política do RLS (42501)
    }

    [Fact]
    public async Task One_tenant_never_reads_another_tenants_rows_and_a_connection_without_tenant_reads_nothing()
    {
        var a = "req_schema_a_" + Guid.NewGuid().ToString("N");
        var b = "req_schema_b_" + Guid.NewGuid().ToString("N");
        await InsertAsOwnerAsync("vertice", a);
        await InsertAsOwnerAsync("acme", b);

        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await TestDb.SetTenantAsync(conn, tx, "vertice");
            Assert.Equal(1, await TestDb.ScalarLongAsync(conn, $"SELECT COUNT(*) FROM audit_log WHERE request_id IN ('{a}', '{b}')", tx));
            Assert.Equal(0, await TestDb.ScalarLongAsync(conn, $"SELECT COUNT(*) FROM audit_log WHERE request_id = '{b}'", tx));
            await tx.CommitAsync();
        }
        // Mesma conexão reaproveitada, agora sem tenant definido: nada visível, nem o tenant anterior.
        Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM audit_log"));
    }

    [Fact]
    public async Task The_catalog_shows_forced_rls_with_only_select_and_insert_policies_and_the_index()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        Assert.Equal(1, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM pg_class WHERE relname = 'audit_log' AND relrowsecurity AND relforcerowsecurity"));
        Assert.Equal(2, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM pg_policies WHERE tablename = 'audit_log'"));
        Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM pg_policies WHERE tablename = 'audit_log' AND cmd NOT IN ('SELECT', 'INSERT')"));
        Assert.Equal(1, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM pg_indexes WHERE tablename = 'audit_log' AND indexdef LIKE '%(tenant_id, \"timestamp\")%'"));
        // timestamp na chave primária, junto de tenant_id.
        Assert.Equal(1, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM pg_indexes WHERE tablename = 'audit_log' AND indexname = 'audit_log_pkey' AND indexdef LIKE '%tenant_id%timestamp%'"));
    }

    [Fact]
    public async Task The_application_role_is_not_the_owner_and_has_only_select_and_insert()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM pg_tables WHERE tablename = 'audit_log' AND tableowner = 'orbita_app'"));
        Assert.Equal(2, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM information_schema.role_table_grants WHERE table_name = 'audit_log' AND grantee = 'orbita_app'"));
        Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM information_schema.role_table_grants WHERE table_name = 'audit_log' AND grantee = 'orbita_app' AND privilege_type NOT IN ('SELECT', 'INSERT')"));
    }

    [Fact]
    public async Task Every_application_table_has_forced_rls_audit_log_included()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);

        // Toda tabela do esquema (menos o histórico do Flyway) tem RLS habilitado e forçado (ADR-002).
        Assert.Equal(0, await TestDb.ScalarLongAsync(conn, @"SELECT COUNT(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname <> 'flyway_schema_history' AND NOT (c.relrowsecurity AND c.relforcerowsecurity)"));
        Assert.Equal(1, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM pg_class WHERE relname = 'audit_log' AND relkind = 'r'"));
    }
}
