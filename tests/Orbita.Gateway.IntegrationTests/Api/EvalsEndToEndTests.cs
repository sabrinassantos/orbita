using System.Net.Http.Json;
using System.Text.Json;
using Orbita.Evals;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>
/// O runner de evals contra o Gateway real (Postgres, token do <c>/dev/token</c>, Simulated). Prova o encanamento, não a qualidade:
/// o Simulated não devolve JSON de juiz, então todos os vereditos são inválidos e o gate reprova.
/// </summary>
public class EvalsEndToEndTests : IDisposable
{
    private readonly string _results = Path.Combine(Path.GetTempPath(), "orbita-evals-e2e-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        GC.SuppressFinalize(this);
        if (Directory.Exists(_results)) Directory.Delete(_results, true);
    }

    private static string CasesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orbita.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "evals", "cases");
    }

    /// <summary>Preço baixo (US$ 0,0001 por token de saída) para o gasto aparecer sem estourar o Teto de 10 USD ao longo de muitas execuções.</summary>
    private static Dictionary<string, string?> CheapPrices()
    {
        var c = new Dictionary<string, string?>();
        foreach (var i in new[] { 0, 1 })
        {
            c[$"Orbita:Models:{i}:InputPricePerMTok"] = "0";
            c[$"Orbita:Models:{i}:OutputPricePerMTok"] = "100";
            c[$"Orbita:Models:{i}:PricePending"] = "false";
        }
        c["Orbita:Limits:RequestsPerWindow"] = "1000"; // 36 pedidos por rodada passam do limite padrão de 30 por minuto
        return c;
    }

    /// <summary>
    /// O runner roda num Tenant temporário (Teto de 10 USD, saldo zerado): o usuário `Evals` do seed vive num banco que persiste
    /// entre as execuções, e o gasto acumulado dele esgotava o Teto e interrompia a rodada antes da primeira chamada.
    /// </summary>
    private static Task<TempTenant> EvalsTenantAsync() => TempTenant.CreateAsync(teamCap: 10m, quota: 1000m);

    private Func<string, string?> Env(TempTenant tenant, string runs = "3") => name => name switch
    {
        "EVALS_TENANT" => tenant.Id,
        "EVALS_USER_SUB" => tenant.Sub(),
        "EVALS_CASES_DIR" => CasesDir(),
        "EVALS_RESULTS_DIR" => _results,
        "EVALS_RUNS" => runs,
        "GATEWAY_URL" => "http://localhost",
        _ => null,
    };

    private static async Task<string> DevToken(HttpClient http, string sub, string tenant)
    {
        using var r = await http.PostAsJsonAsync("/dev/token", new { sub, tenant_id = tenant, client_id = "orbita-dev" });
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("access_token").GetString()!;
    }

    private static async Task<decimal> TeamSpent(HttpClient http, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/usage");
        req.Headers.Authorization = new("Bearer", token);
        using var r = await http.SendAsync(req);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("team_cap").GetProperty("spent_usd").GetDecimal();
    }

    [Fact]
    public async Task A_round_goes_through_the_real_pipeline_and_the_cost_lands_in_the_evals_team_only()
    {
        await using var tenant = await EvalsTenantAsync();
        using var f = new GatewayFactory(omitAuthConfig: true, extraConfig: CheapPrices());
        var http = f.CreateClient();
        var ana = await DevToken(http, TestIssuer.AnaSub, "vertice");
        var bruno = await DevToken(http, TestIssuer.BrunoSub, "acme");
        var evals = await DevToken(http, tenant.Sub(), tenant.Id);
        var (anaBefore, brunoBefore, evalsBefore) = (await TeamSpent(http, ana), await TeamSpent(http, bruno), await TeamSpent(http, evals));
        var calls = f.Simulated.Calls;
        var output = new StringWriter();

        var code = await EvalApp.RunAsync(["--allow-simulated"], Env(tenant), http, output, new DateOnly(2026, 12, 14));

        // 6 casos x 3 execuções x (caso + juiz), todos pelo Gateway real.
        Assert.True(f.Simulated.Calls - calls == 36, $"chamadas={f.Simulated.Calls - calls}; saída do runner:{Environment.NewLine}{output}");
        // Todo veredito do Simulated é inválido (não é JSON de juiz): o gate não se aplica, a rodada termina com 0 e grava o relatório.
        Assert.Equal(EvalApp.Passed, code);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_results)));
        Assert.Contains("NÃO SE APLICA", report);
        Assert.Contains("não medem qualidade", report);
        Assert.Contains("veredito inválido ou falha de chamada (valem nota 1): 18", report);

        // O custo foi para a equipe `Evals`; as equipes de Ana e Bruno não mudaram.
        Assert.True(await TeamSpent(http, evals) > evalsBefore, "o gasto da equipe Evals deveria ter subido");
        Assert.Equal(anaBefore, await TeamSpent(http, ana));
        Assert.Equal(brunoBefore, await TeamSpent(http, bruno));
    }

    [Fact]
    public async Task The_judge_request_goes_to_the_other_alias_through_the_real_gateway()
    {
        await using var tenant = await EvalsTenantAsync();
        using var f = new GatewayFactory(omitAuthConfig: true, extraConfig: CheapPrices());
        var http = f.CreateClient();
        var modelIds = new List<string?>();
        f.Simulated.OnCall = () => { modelIds.Add(f.Simulated.LastModelId); return Task.CompletedTask; };

        var env = Env(tenant, runs: "1");
        await EvalApp.RunAsync(["--allow-simulated"], n => n == "EVALS_CASES_DIR" ? Path.Combine(_results, "cases") : env(n), http, new StringWriter());
        // (diretório de casos inexistente: recusado antes de qualquer pedido)
        Assert.Empty(modelIds);

        Directory.CreateDirectory(Path.Combine(_results, "cases"));
        File.WriteAllText(Path.Combine(_results, "cases", "um.json"),
            """{"id":"um","front":"Office","alias":"orbita-economico","prompt":"oi","rubric":["x"],"max_tokens":50}""");
        var log = new StringWriter();
        await EvalApp.RunAsync(["--allow-simulated"], n => n == "EVALS_CASES_DIR" ? Path.Combine(_results, "cases") : env(n), http, log);

        // Duas chamadas: o caso (econômico) e o juiz (premium), com modelos de provedor diferentes.
        Assert.True(modelIds.Count == 2, $"chamadas={modelIds.Count}; saída do runner:{Environment.NewLine}{log}");
        Assert.NotEqual(modelIds[0], modelIds[1]);
    }
}
