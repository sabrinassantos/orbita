using Npgsql;
using Orbita.Gateway.Data.Persistence;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Db;

public class RlsTests
{
    private static readonly string[] TenantTables = ["plans", "teams", "users"];

    [Fact]
    public async Task App_role_is_not_owner_superuser_or_bypassrls()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);

        await using var role = new NpgsqlCommand(
            "SELECT rolsuper, rolbypassrls, rolcreaterole, rolcreatedb FROM pg_roles WHERE rolname = current_user", conn);
        await using (var r = await role.ExecuteReaderAsync())
        {
            Assert.True(await r.ReadAsync());
            Assert.False(r.GetBoolean(0), "superusuário");
            Assert.False(r.GetBoolean(1), "BYPASSRLS");
            Assert.False(r.GetBoolean(2), "CREATEROLE");
            Assert.False(r.GetBoolean(3), "CREATEDB");
        }

        var owned = await TestDb.ScalarLongAsync(conn,
            @"SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = 'public' AND pg_get_userbyid(c.relowner) = current_user");
        Assert.Equal(0, owned);
    }

    [Theory]
    [InlineData("tenants")]
    [InlineData("plans")]
    [InlineData("teams")]
    [InlineData("users")]
    public async Task Rls_is_enabled_and_forced(string table)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using var cmd = new NpgsqlCommand(
            "SELECT relrowsecurity, relforcerowsecurity FROM pg_class WHERE oid = to_regclass(@t)", conn);
        cmd.Parameters.AddWithValue("t", "public." + table);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.True(r.GetBoolean(0), "RLS habilitado");
        Assert.True(r.GetBoolean(1), "RLS forçado");
    }

    [Fact]
    public async Task Connection_without_tenant_sees_zero_rows()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        foreach (var table in TenantTables.Prepend("tenants"))
            Assert.Equal(0, await TestDb.ScalarLongAsync(conn, $"SELECT count(*) FROM {table}"));
    }

    [Fact]
    public async Task Reused_connection_does_not_see_the_previous_tenant()
    {
        // Pool de uma única conexão física: o segundo uso é garantidamente a mesma conexão.
        var csb = new NpgsqlConnectionStringBuilder(TestDb.AppConnectionString) { MaxPoolSize = 1, MinPoolSize = 0 };
        await using var dataSource = NpgsqlDataSource.Create(csb.ConnectionString);

        int pidFirst, pidSecond;
        await using (var conn = await dataSource.OpenConnectionAsync())
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await TestDb.SetTenantAsync(conn, tx, "vertice");
            Assert.True(await TestDb.ScalarLongAsync(conn, "SELECT count(*) FROM users", tx) > 0);
            pidFirst = conn.ProcessID;
            await tx.CommitAsync();
        }

        await using (var conn = await dataSource.OpenConnectionAsync())
        {
            pidSecond = conn.ProcessID;
            Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT count(*) FROM users"));
            Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT count(*) FROM tenants"));
        }

        Assert.Equal(pidFirst, pidSecond);
    }

    [Fact]
    public async Task Factory_scope_sees_only_its_tenant_and_leaves_no_tenant_behind()
    {
        var factory = new TenantScopedDbContextFactory(NpgsqlDataSource.Create(TestDb.AppConnectionString), []);

        await using (var scope = await factory.BeginAsync("acme"))
        {
            var users = scope.Db.Users.Select(u => u.Sub).ToList();
            Assert.Equal([SeedTests.BrunoSub], users);
        }
        await using (var scope = await factory.BeginAsync("vertice"))
        {
            // O seed do vertice tem Ana e o Usuário dos evals; o Bruno (acme) nunca aparece.
            var users = scope.Db.Users.Select(u => u.Sub).OrderBy(s => s).ToList();
            Assert.Equal([SeedTests.AnaSub, TestIssuer.EvalsSub], users);
        }
    }

    [Fact]
    public async Task Tenants_table_exposes_only_the_session_tenant()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, "acme");

        await using var cmd = new NpgsqlCommand("SELECT id FROM tenants", conn, tx);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.Equal("acme", r.GetString(0));
        Assert.False(await r.ReadAsync());
    }

    [Fact]
    public async Task Cross_tenant_write_is_rejected_by_rls_with_check()
    {
        // O papel da aplicação só tem SELECT nesta change; para provar a política de escrita usamos um
        // papel de teste, não dono e sem BYPASSRLS, com INSERT. O dono também está sujeito ao RLS (FORCE).
        var probe = "rls_probe_" + Guid.NewGuid().ToString("N")[..8];
        await using var owner = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await Exec(owner, $"CREATE ROLE {probe} LOGIN PASSWORD 'probe' NOSUPERUSER NOBYPASSRLS");
        try
        {
            await Exec(owner, $"GRANT USAGE ON SCHEMA public TO {probe}; GRANT SELECT, INSERT ON teams TO {probe}");

            var csb = new NpgsqlConnectionStringBuilder(TestDb.AppConnectionString) { Username = probe, Password = "probe", Pooling = false };
            await using var conn = await TestDb.OpenAsync(csb.ConnectionString);
            await using var tx = await conn.BeginTransactionAsync();
            await TestDb.SetTenantAsync(conn, tx, "vertice");

            await using var bad = new NpgsqlCommand(
                "INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES ('acme', gen_random_uuid(), 'Invasora', 1)", conn, tx);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => bad.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState); // 42501: new row violates row-level security policy
            Assert.Contains("row-level security", ex.MessageText);
            await tx.RollbackAsync();
        }
        finally
        {
            await Exec(owner, $"REVOKE ALL ON teams FROM {probe}; REVOKE ALL ON SCHEMA public FROM {probe}; DROP ROLE {probe}");
        }

        static async Task Exec(NpgsqlConnection c, string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, c);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
