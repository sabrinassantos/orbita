using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class AuthTests
{
    // Banco inalcançável: prova que um token inválido é barrado antes de qualquer consulta.
    private const string DeadDb = "Host=127.0.0.1;Port=1;Database=orbita;Username=x;Password=x;Timeout=1;Command Timeout=1";

    private static string Unsigned(string sub = TestIssuer.AnaSub)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        return $"{B64("{\"alg\":\"none\",\"typ\":\"JWT\"}")}.{B64($"{{\"sub\":\"{sub}\",\"tenant_id\":\"vertice\",\"iss\":\"orbita-dev\",\"aud\":\"orbita-gateway\",\"exp\":{exp}}}")}.";
    }

    public static TheoryData<string, TestIssuer, string> InvalidTokens()
    {
        var data = new TheoryData<string, TestIssuer, string>();
        var issuer = TestIssuer.Orbita();
        var other = TestIssuer.Orbita(); // outra chave RSA, mesmo iss/aud
        var hmac = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64));
        var now = DateTime.UtcNow;

        data.Add("expirado", issuer, issuer.Token(TestIssuer.AnaSub, "vertice", expires: now.AddMinutes(-10), notBefore: now.AddHours(-1)));
        data.Add("nbf futuro", issuer, issuer.Token(TestIssuer.AnaSub, "vertice", notBefore: now.AddMinutes(10), expires: now.AddHours(1)));
        data.Add("iss errado", issuer, issuer.Token(TestIssuer.AnaSub, "vertice", issuer: "outro-emissor"));
        data.Add("aud errada", issuer, issuer.Token(TestIssuer.AnaSub, "vertice", audience: "outra-audiencia"));
        data.Add("chave errada", issuer, other.Token(TestIssuer.AnaSub, "vertice"));
        data.Add("HS256", issuer, issuer.Token(TestIssuer.AnaSub, "vertice", algorithm: SecurityAlgorithms.HmacSha256, signWith: hmac));
        data.Add("alg none", issuer, Unsigned());
        data.Add("lixo", issuer, "isto-nao-e-um-jwt");
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Invalid_token_is_rejected_with_401_before_the_database(string _, TestIssuer issuer, string token)
    {
        using var factory = new GatewayFactory(issuer, appConnectionString: DeadDb);

        var result = await factory.ClientWith(token).GetModels();

        Assert.Equal(401, result.Status);
        Assert.Equal("unauthenticated", result.ErrorCode);
        Assert.Equal("unauthenticated", result.Header("x-orbita-error-code"));
        Assert.StartsWith("req_", result.RequestId);
        Assert.Equal(result.RequestId, result.Header("x-orbita-request-id"));
    }

    [Fact]
    public async Task Request_without_token_is_401()
    {
        using var factory = new GatewayFactory();
        var result = await factory.CreateClient().GetModels();
        Assert.Equal(401, result.Status);
        Assert.Equal("unauthenticated", result.ErrorCode);
    }

    [Fact]
    public async Task Valid_token_in_authorization_and_in_x_api_key_are_equivalent()
    {
        using var factory = new GatewayFactory();
        var token = factory.Issuer.Ana();

        var bearer = await factory.ClientWith(token).GetModels();
        var apiKey = await factory.ClientWith(apiKey: token).GetModels();

        Assert.Equal(200, bearer.Status);
        Assert.Equal(200, apiKey.Status);
        Assert.Equal(bearer.ModelIds(), apiKey.ModelIds());
    }

    [Fact]
    public async Task Tenant_comes_only_from_the_token_not_from_headers()
    {
        using var factory = new GatewayFactory();
        var client = factory.ClientWith(factory.Issuer.Bruno());
        client.DefaultRequestHeaders.Add("x-tenant-id", "vertice");
        client.DefaultRequestHeaders.Add("tenant_id", "vertice");

        var result = await client.GetModels();

        Assert.Equal(200, result.Status);
        Assert.Contains("orbita-premium", result.ModelIds()); // Bruno é de acme (premium), apesar do header
    }

    [Fact]
    public async Task Token_without_tenant_claim_is_401()
    {
        using var factory = new GatewayFactory();
        var result = await factory.ClientWith(factory.Issuer.Token(TestIssuer.AnaSub, tenant: null)).GetModels();
        Assert.Equal(401, result.Status);
    }

    [Fact]
    public async Task Unknown_sub_is_403_user_not_provisioned_and_nothing_is_created()
    {
        using var factory = new GatewayFactory();
        var before = await CountUsers("vertice");

        var result = await factory.ClientWith(factory.Issuer.Token("00000000-0000-4000-8000-00000000dead", "vertice")).GetModels();

        Assert.Equal(403, result.Status);
        Assert.Equal("user_not_provisioned", result.ErrorCode);
        Assert.Equal(before, await CountUsers("vertice"));
    }

    [Fact]
    public async Task Sub_of_another_tenant_is_indistinguishable_from_a_nonexistent_sub()
    {
        using var factory = new GatewayFactory();

        var otherTenant = await factory.ClientWith(factory.Issuer.Token(TestIssuer.BrunoSub, "vertice")).GetModels();
        var nonexistent = await factory.ClientWith(factory.Issuer.Token("00000000-0000-4000-8000-00000000dead", "vertice")).GetModels();

        Assert.Equal(otherTenant.Status, nonexistent.Status);
        Assert.Equal("user_not_provisioned", otherTenant.ErrorCode);
        Assert.Equal(nonexistent.ErrorCode, otherTenant.ErrorCode);
        Assert.Equal(Normalize(nonexistent), Normalize(otherTenant));

        static string Normalize(ApiResult r) =>
            r.Raw.Replace(r.RequestId!, "<id>") + "|" + r.Header("x-orbita-error-code") + "|" +
            string.Join(",", r.Response.Content.Headers.Select(h => h.Key + "=" + string.Join(";", h.Value)).Where(h => !h.StartsWith("Content-Length")));
    }

    [Fact]
    public async Task Plan_change_in_the_database_applies_without_reissuing_the_token()
    {
        var tenant = "tmp-" + Guid.NewGuid().ToString("N")[..8];
        var sub = Guid.NewGuid().ToString();
        var basic = Guid.NewGuid();
        var premium = Guid.NewGuid();
        var team = Guid.NewGuid();
        await Owner(tenant, $@"
            INSERT INTO tenants (id, name) VALUES ('{tenant}', 'Temp');
            INSERT INTO plans (tenant_id, id, code, name, monthly_quota_usd, allowed_aliases) VALUES
              ('{tenant}', '{basic}', 'basico', 'Básico', 1, ARRAY['orbita-economico']),
              ('{tenant}', '{premium}', 'premium', 'Premium', 5, ARRAY['orbita-economico','orbita-premium']);
            INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES ('{tenant}', '{team}', 'T', 10);
            INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES ('{sub}', '{tenant}', '{team}', '{basic}', 'Temp');");
        try
        {
            using var factory = new GatewayFactory();
            var client = factory.ClientWith(factory.Issuer.Token(sub, tenant)); // um único token

            Assert.Equal(["orbita-auto", "orbita-economico"], (await client.GetModels()).ModelIds());

            await Owner(tenant, $"UPDATE users SET plan_id = '{premium}' WHERE sub = '{sub}'");

            Assert.Equal(["orbita-auto", "orbita-economico", "orbita-premium"], (await client.GetModels()).ModelIds());
        }
        finally
        {
            await Owner(tenant, $"DELETE FROM users WHERE tenant_id = '{tenant}'; DELETE FROM teams WHERE tenant_id = '{tenant}'; DELETE FROM plans WHERE tenant_id = '{tenant}'; DELETE FROM tenants WHERE id = '{tenant}'");
        }
    }

    [Fact]
    public async Task Dev_token_in_development_is_accepted_and_carries_azp()
    {
        using var factory = new GatewayFactory(omitAuthConfig: true); // valida pela chave de dev
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/dev/token", new { sub = TestIssuer.AnaSub, tenant_id = "vertice", client_id = "orbita-dev" });
        var issued = await ApiHelpers.Read(response);
        Assert.Equal(200, issued.Status);
        var token = issued.Body.GetProperty("access_token").GetString()!;

        var jwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.Equal("orbita-dev", jwt.Claims.First(c => c.Type == "azp").Value);
        Assert.DoesNotContain(jwt.Claims, c => c.Type is "team_id" or "plan_id" or "email" or "name");

        Assert.Equal(200, (await factory.ClientWith(token).GetModels()).Status);
    }

    [Fact]
    public async Task Dev_token_survives_a_gateway_restart_because_the_key_is_kept_in_a_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "orbita-restart-" + Guid.NewGuid().ToString("N"));
        try
        {
            string token;
            using (var first = new GatewayFactory(omitAuthConfig: true, devKeyDir: dir))
            {
                var response = await first.CreateClient().PostAsJsonAsync("/dev/token", new { sub = TestIssuer.AnaSub, tenant_id = "vertice", client_id = "orbita-dev" });
                token = (await ApiHelpers.Read(response)).Body.GetProperty("access_token").GetString()!;
                Assert.Equal(200, (await first.ClientWith(token).GetModels()).Status);
            }

            Assert.True(File.Exists(Path.Combine(dir, "dev.pem")));
            using var second = new GatewayFactory(omitAuthConfig: true, devKeyDir: dir);
            Assert.Equal(200, (await second.ClientWith(token).GetModels()).Status);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Dev_token_does_not_exist_outside_development()
    {
        var config = new Dictionary<string, string?> { ["Orbita:Models:0:PricePending"] = "false", ["Orbita:Models:1:PricePending"] = "false" };
        using var factory = new GatewayFactory(environment: "Production", extraConfig: config);

        var response = await factory.CreateClient().PostAsJsonAsync("/dev/token", new { sub = TestIssuer.AnaSub, tenant_id = "vertice", client_id = "orbita-dev" });

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void Startup_fails_outside_development_without_public_key_or_authority()
    {
        var config = new Dictionary<string, string?> { ["Orbita:Models:0:PricePending"] = "false", ["Orbita:Models:1:PricePending"] = "false" };
        using var factory = new GatewayFactory(environment: "Production", omitAuthConfig: true, extraConfig: config);

        var ex = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(ex);
        Assert.Contains("Autenticação não configurada", Flatten(ex));
    }

    private static string Flatten(Exception? ex) => ex is null ? "" : ex.Message + " " + Flatten(ex.InnerException);

    private static async Task<long> CountUsers(string tenant)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, tenant);
        return await TestDb.ScalarLongAsync(conn, "SELECT count(*) FROM users", tx);
    }

    internal static async Task Owner(string tenant, string sql)
    {
        await using var conn = await TestDb.OpenAsync(TestDb.OwnerConnectionString);
        await using var tx = await conn.BeginTransactionAsync();
        await TestDb.SetTenantAsync(conn, tx, tenant);
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }
}
