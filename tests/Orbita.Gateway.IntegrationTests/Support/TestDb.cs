using Npgsql;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Acesso ao Postgres do compose, com o papel dono (migrations) ou o papel da aplicação.</summary>
public static class TestDb
{
    private static string Env(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    private static string Host => Env("ORBITA_TEST_DB_HOST", "127.0.0.1");
    private static string Port => Env("ORBITA_TEST_DB_PORT", "5433");

    public static string OwnerConnectionString => Build("orbita_owner", Env("ORBITA_OWNER_PASSWORD", "dev-only-owner"));
    public static string AppConnectionString => Build("orbita_app", Env("ORBITA_APP_PASSWORD", "dev-only-app"));

    private static string Build(string user, string password) =>
        $"Host={Host};Port={Port};Database=orbita;Username={user};Password={password};Maximum Pool Size=20";

    public static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        return conn;
    }

    /// <summary>Define o tenant da sessão dentro da transação atual (escopo de transação).</summary>
    public static async Task SetTenantAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string tenantId)
    {
        await using var cmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true)", conn, tx);
        cmd.Parameters.AddWithValue("t", tenantId);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<long> ScalarLongAsync(NpgsqlConnection conn, string sql, NpgsqlTransaction? tx = null)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    /// <summary>Executa o SQL numa transação do papel dono, com o tenant definido, e confere que o banco o recusa.</summary>
    public static async Task<PostgresException> AssertRejectedAsync(string tenantId, string sql)
    {
        await using var conn = await OpenAsync(OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await SetTenantAsync(conn, tx, tenantId);
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await tx.RollbackAsync();
        return ex;
    }

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orbita.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Orbita.sln não encontrado acima de " + AppContext.BaseDirectory);
    }
}
