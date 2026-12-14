using Npgsql;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Db;

public class BudgetSchemaTests
{
    [Fact]
    public async Task Reservations_of_another_tenant_are_invisible_and_cannot_be_written()
    {
        await using var vertice = await TempTenant.CreateAsync(10, 10);
        await using var acme = await TempTenant.CreateAsync(10, 10);
        await acme.SeedSpentAsync(acme.Sub(), 1, BudgetConfig.Now);

        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, vertice.Id);
        Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM budget_reservations", tx));

        await using var insert = new NpgsqlCommand($@"INSERT INTO budget_reservations
            (tenant_id, id, request_id, team_id, user_sub, period, reserved_usd, state, created_at, expires_at)
            VALUES ('{acme.Id}', '{Guid.NewGuid()}', 'x', '{acme.Team}', '{acme.Sub()}', '2026-12-01', 1, 'open', now(), now() + interval '5 minutes')", conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal("42501", ex.SqlState); // violação de política de RLS
    }

    [Fact]
    public async Task Connection_without_tenant_sees_no_reservations()
    {
        await using var t = await TempTenant.CreateAsync(10, 10);
        await t.SeedSpentAsync(t.Sub(), 1, BudgetConfig.Now);

        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);

        Assert.Equal(0, await TestDb.ScalarLongAsync(conn, "SELECT COUNT(*) FROM budget_reservations"));
    }

    [Fact]
    public async Task Application_role_cannot_delete_reservations_but_can_change_their_state()
    {
        await using var t = await TempTenant.CreateAsync(10, 10);
        await t.SeedOpenAsync(t.Sub(), 1, BudgetConfig.Now, BudgetConfig.Now.AddMinutes(5));

        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, t.Id);
        await using var update = new NpgsqlCommand("UPDATE budget_reservations SET state = 'released'", conn, tx);
        Assert.Equal(1, await update.ExecuteNonQueryAsync());
        await using var delete = new NpgsqlCommand("DELETE FROM budget_reservations", conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
        Assert.Equal("42501", ex.SqlState); // permissão negada
    }

    [Fact]
    public async Task Application_role_can_lock_the_team_row_but_cannot_change_the_cap()
    {
        await using var t = await TempTenant.CreateAsync(10, 10);

        await using var conn = await TestDb.OpenAsync(TestDb.AppConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, t.Id);
        await using var lockRow = new NpgsqlCommand($"SELECT 1 FROM teams WHERE tenant_id = '{t.Id}' AND id = '{t.Team}' FOR UPDATE", conn, tx);
        Assert.Equal(1, Convert.ToInt32(await lockRow.ExecuteScalarAsync()));
        await using var changeCap = new NpgsqlCommand($"UPDATE teams SET monthly_cap_usd = 999999 WHERE tenant_id = '{t.Id}'", conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => changeCap.ExecuteNonQueryAsync());
        Assert.Equal("42501", ex.SqlState);
    }

    [Fact]
    public async Task Table_has_forced_rls_and_is_not_owned_by_the_application_role()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);

        Assert.Equal(1, await TestDb.ScalarLongAsync(conn,
            "SELECT COUNT(*) FROM pg_class WHERE relname = 'budget_reservations' AND relrowsecurity AND relforcerowsecurity"));
        Assert.Equal(0, await TestDb.ScalarLongAsync(conn,
            "SELECT COUNT(*) FROM pg_tables WHERE tablename = 'budget_reservations' AND tableowner = 'orbita_app'"));
    }

    [Fact]
    public async Task One_reservation_per_request_id()
    {
        await using var t = await TempTenant.CreateAsync(10, 10);
        var sql = $@"INSERT INTO budget_reservations (tenant_id, id, request_id, team_id, user_sub, period, reserved_usd, state, created_at, expires_at)
            VALUES ('{t.Id}', '{Guid.NewGuid()}', 'req_dup', '{t.Team}', '{t.Sub()}', '2026-12-01', 1, 'open', now(), now() + interval '5 minutes')";
        await TempTenant.Exec(t.Id, sql);

        var ex = await TestDb.AssertRejectedAsync(t.Id, sql);

        Assert.Equal("23505", ex.SqlState);
    }
}
