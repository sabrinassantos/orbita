using Npgsql;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Db;

public class TenancySchemaTests
{
    private const string VerticeTeam = "11111111-0000-4000-8000-0000000000a1";
    private const string AcmeTeam = "22222222-0000-4000-8000-0000000000a1";
    private const string VerticeBasic = "11111111-0000-4000-8000-000000000001";
    private const string AcmePlan = "22222222-0000-4000-8000-000000000001";

    [Fact]
    public async Task Team_without_cap_is_rejected()
    {
        var ex = await TestDb.AssertRejectedAsync("vertice",
            "INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES ('vertice', gen_random_uuid(), 'Sem teto', NULL)");
        Assert.Equal(PostgresErrorCodes.NotNullViolation, ex.SqlState);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task Team_with_zero_or_negative_cap_is_rejected(string cap)
    {
        var ex = await TestDb.AssertRejectedAsync("vertice",
            $"INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES ('vertice', gen_random_uuid(), 'Teto {cap}', {cap})");
        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
    }

    [Fact]
    public async Task User_with_team_of_another_tenant_is_rejected()
    {
        // O RLS esconde a equipe de acme na sessão de vertice; a FK composta também a recusaria.
        var ex = await TestDb.AssertRejectedAsync("vertice",
            $"INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES ('x-1', 'vertice', '{AcmeTeam}', '{VerticeBasic}', 'X')");
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
    }

    [Fact]
    public async Task User_with_plan_of_another_tenant_is_rejected()
    {
        var ex = await TestDb.AssertRejectedAsync("vertice",
            $"INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES ('x-2', 'vertice', '{VerticeTeam}', '{AcmePlan}', 'X')");
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
    }

    [Fact]
    public async Task User_without_team_or_plan_is_rejected()
    {
        var noTeam = await TestDb.AssertRejectedAsync("vertice",
            $"INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES ('x-3', 'vertice', NULL, '{VerticeBasic}', 'X')");
        var noPlan = await TestDb.AssertRejectedAsync("vertice",
            $"INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES ('x-4', 'vertice', '{VerticeTeam}', NULL, 'X')");
        Assert.Equal(PostgresErrorCodes.NotNullViolation, noTeam.SqlState);
        Assert.Equal(PostgresErrorCodes.NotNullViolation, noPlan.SqlState);
    }

    [Fact]
    public async Task Plan_without_aliases_or_with_zero_quota_is_rejected()
    {
        var noAliases = await TestDb.AssertRejectedAsync("vertice",
            "INSERT INTO plans (tenant_id, id, code, name, monthly_quota_usd, allowed_aliases) VALUES ('vertice', gen_random_uuid(), 'vazio', 'Vazio', 1, ARRAY[]::text[])");
        var zeroQuota = await TestDb.AssertRejectedAsync("vertice",
            "INSERT INTO plans (tenant_id, id, code, name, monthly_quota_usd, allowed_aliases) VALUES ('vertice', gen_random_uuid(), 'zero', 'Zero', 0, ARRAY['orbita-economico'])");
        Assert.Equal(PostgresErrorCodes.CheckViolation, noAliases.SqlState);
        Assert.Equal(PostgresErrorCodes.CheckViolation, zeroQuota.SqlState);
    }
}
