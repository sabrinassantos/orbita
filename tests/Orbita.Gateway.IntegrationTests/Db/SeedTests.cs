using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Db;

public class SeedTests
{
    private static readonly string[] BasicAliases = ["orbita-economico"];
    private static readonly string[] PremiumAliases = ["orbita-economico", "orbita-premium"];

    public const string AnaSub = "a0000000-0000-4000-8000-000000000001";
    public const string BrunoSub = "b0000000-0000-4000-8000-000000000002";

    private static async Task<string> SnapshotAsync()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        var parts = new List<string>();
        foreach (var tenant in new[] { "acme", "vertice" })
        {
            await using var tx = await conn.BeginTransactionAsync();
            await TestDb.SetTenantAsync(conn, tx, tenant);
            await using var cmd = new Npgsql.NpgsqlCommand(
                @"SELECT
                    (SELECT count(*) FROM tenants) || '|' || (SELECT count(*) FROM teams) || '|' ||
                    (SELECT count(*) FROM plans)   || '|' || (SELECT count(*) FROM users) || '|' ||
                    coalesce((SELECT string_agg(sub || ':' || plan_id || ':' || team_id, ',' ORDER BY sub) FROM users), '')",
                conn, tx);
            parts.Add(tenant + "=" + (string)(await cmd.ExecuteScalarAsync())!);
            await tx.RollbackAsync();
        }
        return string.Join(";", parts);
    }

    [Fact]
    public async Task Seed_applied_twice_does_not_duplicate()
    {
        var before = await SnapshotAsync();

        var sql = await File.ReadAllTextAsync(Path.Combine(TestDb.RepoRoot(), "db", "seed", "R__seed_dev.sql"));
        await using (var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString))
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await using var cmd = new Npgsql.NpgsqlCommand(sql, conn, tx);
            await cmd.ExecuteNonQueryAsync();
            await tx.CommitAsync();
        }

        Assert.Equal(before, await SnapshotAsync());
    }

    [Fact]
    public async Task Ana_is_in_vertice_basic_and_Bruno_in_acme_premium()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);

        async Task<(string tenant, string plan, string display)> UserAsync(string tenant, string sub)
        {
            await using var tx = await conn.BeginTransactionAsync();
            await TestDb.SetTenantAsync(conn, tx, tenant);
            await using var cmd = new Npgsql.NpgsqlCommand(
                "SELECT u.tenant_id, p.code, u.display_name FROM users u JOIN plans p ON p.tenant_id = u.tenant_id AND p.id = u.plan_id WHERE u.sub = @s", conn, tx);
            cmd.Parameters.AddWithValue("s", sub);
            await using var r = await cmd.ExecuteReaderAsync();
            Assert.True(await r.ReadAsync());
            return (r.GetString(0), r.GetString(1), r.GetString(2));
        }

        Assert.Equal(("vertice", "basico", "Ana"), await UserAsync("vertice", AnaSub));
        Assert.Equal(("acme", "premium", "Bruno"), await UserAsync("acme", BrunoSub));
    }

    [Fact]
    public async Task Basic_plan_allows_only_economic_alias_and_premium_allows_both()
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, "vertice");
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT code, allowed_aliases, monthly_quota_usd FROM plans ORDER BY code", conn, tx);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.Equal("basico", r.GetString(0));
        Assert.Equal(BasicAliases, r.GetFieldValue<string[]>(1));
        Assert.True(r.GetDecimal(2) > 0);
        Assert.True(await r.ReadAsync());
        Assert.Equal(PremiumAliases, r.GetFieldValue<string[]>(1));
    }
}
