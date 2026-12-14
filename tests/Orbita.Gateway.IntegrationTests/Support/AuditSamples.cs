using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Masking;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Linhas e consultas da Trilha de auditoria para os testes.</summary>
public static class AuditSamples
{
    public static AuditRecord For(string tenantId, string? requestId = null, string status = "ok") => new(
        tenantId, requestId ?? "req_test_" + Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow,
        null, null, null, null, null, null, null, null, null, null, status, status == "ok" ? null : "invalid_request",
        new Dictionary<string, int>());

    /// <summary>Todas as colunas da linha como JSON, lidas com o papel dono sob o RLS do tenant.</summary>
    public static async Task<string?> RowJsonAsync(string tenantId, string requestId)
    {
        var rows = await RowsJsonAsync(tenantId, requestId);
        return rows.SingleOrDefault();
    }

    public static async Task<List<string>> RowsJsonAsync(string tenantId, string requestId)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, tenantId);
        await using var cmd = new Npgsql.NpgsqlCommand("SELECT row_to_json(a)::text FROM audit_log a WHERE tenant_id = @t AND request_id = @r", conn, tx);
        cmd.Parameters.AddWithValue("t", tenantId);
        cmd.Parameters.AddWithValue("r", requestId);
        var list = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) list.Add(reader.GetString(0));
        return list;
    }

    public static async Task<long> CountAsync(string tenantId)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, tenantId);
        return await TestDb.ScalarLongAsync(conn, $"SELECT COUNT(*) FROM audit_log WHERE tenant_id = '{tenantId}'", tx);
    }

    /// <summary>CPF sintético com dígitos verificadores válidos, gerado a partir de nove dígitos (nunca dado real).</summary>
    public static string Cpf(int seed = 1, bool formatted = true)
    {
        var d = new int[11];
        var n = (seed * 7919 + 123456789) % 1_000_000_000;
        for (var i = 8; i >= 0; i--) { d[i] = n % 10; n /= 10; }
        if (d.Distinct().Count() == 1) d[0] = (d[0] + 1) % 10;
        for (var k = 9; k <= 10; k++)
        {
            var sum = 0;
            for (var i = 0; i < k; i++) sum += d[i] * (k + 1 - i);
            var r = sum * 10 % 11;
            d[k] = r == 10 ? 0 : r;
        }
        var digits = string.Concat(d);
        return formatted ? $"{digits[..3]}.{digits[3..6]}.{digits[6..9]}-{digits[9..]}" : digits;
    }
}
