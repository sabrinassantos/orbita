using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>
/// A página do Office (<c>web/office/</c>) servida pelo Gateway e o fluxo que ela faz (token como <c>orbita-office</c>,
/// <c>/v1/messages</c>, <c>/v1/usage</c>) contra o Gateway real. O JavaScript em si não roda aqui (sem Node no MVA).
/// </summary>
public partial class OfficeWebTests
{
    private const string AnaSub = TestIssuer.AnaSub;
    private const string BrunoSub = TestIssuer.BrunoSub;
    private static readonly string[] PageFiles = ["index.html", "office.js", "office-core.js", "office.css"];

    private static string OfficeDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orbita.sln"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Orbita.sln não encontrado"), "web", "office");
    }

    private static string Source(string file) => File.ReadAllText(Path.Combine(OfficeDir(), file));

    // URL absoluta (http, https ou sem esquema) em atributo, import ou url(): comentários com "//" não contam.
    [GeneratedRegex(@"https?://|(src|href|from|import|url\()\s*=?\s*['""(]?\s*['""]?//", RegexOptions.IgnoreCase)]
    private static partial Regex ExternalUrl();

    // ---------- servir a página ----------

    [Theory]
    [InlineData("/office/", "text/html")]
    [InlineData("/office/index.html", "text/html")]
    [InlineData("/office/office.js", "javascript")]
    [InlineData("/office/office-core.js", "javascript")]
    [InlineData("/office/office.css", "text/css")]
    public async Task The_page_is_served_without_a_token(string path, string contentType)
    {
        using var f = new GatewayFactory(omitAuthConfig: true);
        var r = await f.CreateClient().GetAsync(path);

        Assert.Equal(200, (int)r.StatusCode);
        Assert.Contains(contentType, r.Content.Headers.ContentType!.ToString());
    }

    [Fact]
    public async Task The_page_is_the_one_in_web_office()
    {
        using var f = new GatewayFactory(omitAuthConfig: true);
        var served = await f.CreateClient().GetStringAsync("/office/office.js");
        Assert.Equal(Source("office.js").ReplaceLineEndings(), served.ReplaceLineEndings());
    }

    [Fact]
    public async Task Office_without_the_slash_redirects_and_a_missing_file_is_404()
    {
        using var f = new GatewayFactory(omitAuthConfig: true);
        var client = f.CreateClient(new() { AllowAutoRedirect = false });

        Assert.EndsWith("/office/", (await client.GetAsync("/office")).Headers.Location?.OriginalString);
        Assert.Equal(404, (int)(await client.GetAsync("/office/nao-existe.js")).StatusCode);
    }

    [Fact]
    public async Task The_api_stays_protected()
    {
        using var f = new GatewayFactory(omitAuthConfig: true);
        var r = await f.CreateClient().GetUsage();

        Assert.Equal(401, r.Status);
        Assert.Equal("unauthenticated", r.ErrorCode);
    }

    // ---------- regras estáticas da página ----------

    [Fact]
    public void No_file_of_the_page_references_an_external_host()
    {
        foreach (var path in Directory.EnumerateFiles(OfficeDir()))
            Assert.DoesNotMatch(ExternalUrl(), File.ReadAllText(path));
    }

    [Fact]
    public void The_page_has_exactly_the_expected_files()
    {
        Assert.Equal(PageFiles.Order(), Directory.EnumerateFiles(OfficeDir()).Select(Path.GetFileName).Where(n => n != ".gitkeep").Order());
    }

    [Fact]
    public void The_scripts_identify_as_the_office_front_and_never_keep_content()
    {
        var js = Source("office-core.js") + Source("office.js");

        Assert.Matches(@"CLIENT_ID\s*=\s*['""]orbita-office['""]", js);
        Assert.Matches(@"MODEL_ALIAS\s*=\s*['""]orbita-auto['""]", js);
        Assert.DoesNotMatch(@"\bstream\b", js);
        foreach (var forbidden in new[] { "localStorage", "sessionStorage", "document.cookie", "indexedDB", "innerHTML", "console." })
            Assert.DoesNotContain(forbidden, js);
    }

    [Fact]
    public void The_test_users_of_the_page_are_the_seed_users()
    {
        var core = Source("office-core.js");

        Assert.Contains(AnaSub, core);
        Assert.Contains(BrunoSub, core);
    }

    [Fact]
    public async Task The_error_table_of_the_page_covers_the_gateway_codes_the_flow_can_hit()
    {
        var js = Source("office-core.js");
        foreach (var code in new[] { "budget_exceeded", "rate_limited", "context_too_large", "alias_not_allowed", "user_not_provisioned" })
            Assert.Contains(code, js);

        // E o Gateway real devolve mesmo esses códigos nos casos que a página trata.
        using var f = new GatewayFactory(omitAuthConfig: true, extraConfig: new() { ["Orbita:Models:0:MaxInputTokens"] = "2" });
        var token = await f.DevTokenAsync(AnaSub, "vertice", "orbita-office");
        var r = await f.ClientWith(token).PostMessages(new { model = "orbita-auto", max_tokens = 10, messages = new[] { new { role = "user", content = new string('a', 600) } } });
        Assert.Equal("context_too_large", r.ErrorCode);
    }

    // ---------- o fluxo da página contra o Gateway ----------

    [Fact]
    public async Task A_user_summarizes_a_text_with_pii_and_the_gateway_audits_the_office_front()
    {
        // Usuário de um Tenant temporário: a consulta da última linha de auditoria não disputa com outros testes que usam Ana.
        await using var t = await TempTenant.CreateAsync(100, 100);
        await t.AddUserAsync(premium: false);
        using var f = new GatewayFactory(omitAuthConfig: true);
        var cpf = AuditSamples.Cpf(31);
        var text = $"Ata: Maria (CPF {cpf}, maria@example.com) aprovou o orçamento.";
        var token = await f.DevTokenAsync(t.Sub(), t.Id, "orbita-office");

        // O mesmo corpo que a página monta: orbita-auto, sem streaming, instrução em system.
        var r = await f.ClientWith(token).PostMessages(new
        {
            model = "orbita-auto", max_tokens = 1024, system = "Você resume atas.",
            messages = new[] { new { role = "user", content = text } },
        });

        Assert.Equal(200, r.Status);
        var summary = r.Body.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains(cpf, summary);
        Assert.Contains("maria@example.com", summary);
        Assert.DoesNotContain("[CPF_1]", summary);
        Assert.DoesNotContain(f.Simulated.LastTexts, t => t.Contains(cpf) || t.Contains("maria@example.com"));
        Assert.NotNull(r.Header("x-orbita-route-alias"));
        Assert.Equal("Office", await t.ScalarAsync<string>($"SELECT frente FROM audit_log WHERE tenant_id = '{t.Id}' ORDER BY \"timestamp\" DESC LIMIT 1"));
    }

    [Fact]
    public async Task The_meter_shows_the_usage_of_each_user_with_their_own_plan()
    {
        using var f = new GatewayFactory(omitAuthConfig: true);
        var ana = f.ClientWith(await f.DevTokenAsync(AnaSub, "vertice", "orbita-office"));
        var bruno = f.ClientWith(await f.DevTokenAsync(BrunoSub, "acme", "orbita-office"));

        // O gasto é de um Usuário de Tenant temporário: Ana e Bruno só são lidos, para não disputar a auditoria com outros testes.
        await using var t = await TempTenant.CreateAsync(100, 100);
        await t.AddUserAsync(premium: false);
        var user = f.ClientWith(await f.DevTokenAsync(t.Sub(), t.Id, "orbita-office"));
        var before = (await user.GetUsage()).Body.GetProperty("quota").GetProperty("spent_usd").GetDecimal();
        Assert.Equal(200, (await user.PostMessages(ApiHelpers.Message(model: "orbita-auto", text: "Resuma esta ata."))).Status);
        var after = (await user.GetUsage()).Body.GetProperty("quota").GetProperty("spent_usd").GetDecimal();
        Assert.True(after >= before);
        var a = await ana.GetUsage();
        var b = await bruno.GetUsage();

        Assert.Equal(200, a.Status);
        foreach (var key in new[] { "spent_usd", "reserved_usd", "limit_usd", "percent" })
        {
            Assert.True(a.Body.GetProperty("quota").TryGetProperty(key, out _), key);
            Assert.True(a.Body.GetProperty("team_cap").TryGetProperty(key, out _), key);
        }
        Assert.True(b.Body.GetProperty("quota").GetProperty("limit_usd").GetDecimal() > a.Body.GetProperty("quota").GetProperty("limit_usd").GetDecimal());
        Assert.NotEqual(a.Body.GetProperty("team_cap").GetProperty("limit_usd").GetDecimal(), b.Body.GetProperty("team_cap").GetProperty("limit_usd").GetDecimal());
    }

    [Fact]
    public async Task Outside_development_the_dev_token_is_missing_but_the_page_is_still_served()
    {
        var config = new Dictionary<string, string?> { ["Orbita:Models:0:PricePending"] = "false", ["Orbita:Models:1:PricePending"] = "false" };
        using var f = new GatewayFactory(environment: "Production", extraConfig: config);
        var client = f.CreateClient();

        Assert.Equal(404, (int)(await client.PostAsJsonAsync("/dev/token", new { sub = AnaSub, tenant_id = "vertice", client_id = "orbita-office" })).StatusCode);
        Assert.Equal(200, (int)(await client.GetAsync("/office/")).StatusCode);
    }
}
