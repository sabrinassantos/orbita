using System.Diagnostics;
using System.Text.Json;
using Orbita.Dev.Cli;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>A CLI `orbita` inteira contra o Gateway real de teste (Postgres, token do /dev/token, Simulated): só o `git` e o terminal são trocados.</summary>
public class DevCliTests : IDisposable
{
    private const string AnaSub = "a0000000-0000-4000-8000-000000000001";
    private readonly List<string> _temp = [];

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        foreach (var d in _temp.Where(Directory.Exists))
        {
            // No Windows os objetos do git são somente leitura.
            foreach (var file in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(d, true);
        }
    }

    private sealed class StubGit(string diff) : IGit
    {
        public Task<GitResult> DiffAsync(string repo, string reference, CancellationToken ct = default) => Task.FromResult(new GitResult(0, diff, ""));
    }

    private sealed record Run(int Code, string Out, string Err);

    private static async Task<Run> RunCli(GatewayFactory f, IGit git, Dictionary<string, string?>? env, params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var vars = new Dictionary<string, string?> { ["ORBITA_GATEWAY_URL"] = "http://localhost" };
        if (env is not null) foreach (var (k, v) in env) vars[k] = v;
        var code = await new CliApp(f.Server.CreateHandler(), TimeSpan.FromSeconds(30), git, o, e, n => vars.GetValueOrDefault(n)).RunAsync(args);
        return new Run(code, o.ToString(), e.ToString());
    }

    private static Task<Run> Review(GatewayFactory f, string diff, Dictionary<string, string?>? env = null, params string[] more) =>
        RunCli(f, new StubGit(diff), env, ["review", "--diff", "HEAD~1", .. more]);

    private string TempAgent(string model)
    {
        var dir = Path.Combine(Path.GetTempPath(), "orbita-cli-it-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _temp.Add(dir);
        var path = Path.Combine(dir, "agente.md");
        File.WriteAllText(path, $"name: teste\nmodel: {model}\nmax_tokens: 200\n---\nInstrução marcador-agente-integracao.");
        return path;
    }

    private static string BigDiff() => "+" + new string('x', 7000) + "\n"; // acima de 2.000 tokens estimados: a Rota quer o premium

    private static GatewayFactory Factory(Dictionary<string, string?>? config = null) => new(omitAuthConfig: true, extraConfig: config);

    [Fact]
    public async Task A_user_gets_a_review_and_the_gateway_audits_it_as_the_dev_front()
    {
        // Tenant próprio: a auditoria do `vertice` é compartilhada com os outros testes (que rodam em paralelo e usam a Ana),
        // então "a última linha da Ana" podia ser a de outro teste. Aqui só existe a linha deste Pedido.
        await using var tenant = await TempTenant.CreateAsync(teamCap: 10m, quota: 10m);
        using var f = Factory();
        var calls = f.Simulated.Calls;
        var env = new Dictionary<string, string?> { ["ORBITA_TOKEN"] = await f.DevTokenAsync(tenant.Sub(), tenant.Id, "orbita-dev") };

        var run = await Review(f, "+linha-de-teste-integracao\n", env);

        Assert.Equal(0, run.Code);
        Assert.False(string.IsNullOrWhiteSpace(run.Out));
        Assert.Equal(1, f.Simulated.Calls - calls);
        Assert.Contains(f.Simulated.LastTexts, t => t.Contains("+linha-de-teste-integracao"));
        Assert.Contains(f.Simulated.LastTexts, t => t.Contains("revisor de código"));
        Assert.Contains("Consumo do mês", run.Err);
        Assert.Equal(1, await tenant.ScalarAsync<long>($"SELECT COUNT(*) FROM audit_log WHERE tenant_id = '{tenant.Id}'"));
        Assert.Equal("Dev", await tenant.ScalarAsync<string>($"SELECT frente FROM audit_log WHERE tenant_id = '{tenant.Id}'"));
    }

    [Fact]
    public async Task A_secret_in_the_diff_reaches_the_provider_masked_and_the_cli_does_not_touch_it()
    {
        using var f = Factory();

        var run = await Review(f, "+password=abc12345\n");

        Assert.Equal(0, run.Code);
        Assert.Contains(f.Simulated.LastTexts, t => t.Contains("password=[PASSWORD_1]"));
        Assert.DoesNotContain(f.Simulated.LastTexts, t => t.Contains("abc12345"));
    }

    [Fact]
    public async Task Ana_with_a_big_diff_gets_the_economic_model_while_an_explicit_premium_agent_is_refused_for_her()
    {
        using var f = Factory();

        var auto = await Review(f, BigDiff());
        var autoModel = f.Simulated.LastModelId;
        var economic = await Review(f, "+x\n", null, "--agent", TempAgent("orbita-economico"));
        var economicModel = f.Simulated.LastModelId;
        var callsBefore = f.Simulated.Calls;
        var premium = await Review(f, "+x\n", null, "--agent", TempAgent("orbita-premium"));

        Assert.Equal(0, auto.Code);
        Assert.Equal(economicModel, autoModel); // premium negado pelo Plano básico: cai no econômico, sem 403
        Assert.Equal(0, economic.Code);
        Assert.Equal(2, premium.Code);
        Assert.Contains("Plano", premium.Err);
        Assert.Equal(callsBefore, f.Simulated.Calls);
    }

    [Fact]
    public async Task A_custom_agent_instructions_and_alias_reach_the_gateway()
    {
        using var f = Factory();
        await Review(f, "+x\n", null, "--agent", TempAgent("orbita-economico"));

        Assert.Contains(f.Simulated.LastTexts, t => t.Contains("marcador-agente-integracao"));
    }

    [Fact]
    public async Task Bruno_with_the_premium_plan_can_use_the_premium_alias()
    {
        using var f = Factory();
        await Review(f, "+x\n", null, "--agent", TempAgent("orbita-economico"));
        var economicModel = f.Simulated.LastModelId;

        var run = await Review(f, "+x\n", null, "--agent", TempAgent("orbita-premium"), "--user", "bruno");

        Assert.Equal(0, run.Code);
        Assert.NotEqual(economicModel, f.Simulated.LastModelId);
    }

    [Fact]
    public async Task Usage_shows_each_user_only_their_own_numbers_straight_from_the_gateway()
    {
        using var f = Factory();
        var ana = await RunCli(f, new StubGit(""), null, "usage", "--json");
        var bruno = await RunCli(f, new StubGit(""), null, "usage", "--json", "--user", "bruno");

        using var a = JsonDocument.Parse(ana.Out);
        using var b = JsonDocument.Parse(bruno.Out);
        Assert.Equal(0, ana.Code);
        Assert.Equal(0, bruno.Code);
        // Planos diferentes, equipes diferentes: nenhum dos dois enxerga o limite do outro.
        Assert.NotEqual(a.RootElement.GetProperty("quota").GetProperty("limit_usd").GetDecimal(), b.RootElement.GetProperty("quota").GetProperty("limit_usd").GetDecimal());
        Assert.NotEqual(a.RootElement.GetProperty("team_cap").GetProperty("limit_usd").GetDecimal(), b.RootElement.GetProperty("team_cap").GetProperty("limit_usd").GetDecimal());
        // E o que a CLI imprime é o que o Gateway devolve para Ana. Só período e limites são comparados: gasto e reservado
        // mudam a qualquer pedido de outro teste que use a Ana em paralelo (a igualdade do JSON inteiro é do teste unitário).
        using var http = f.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/usage");
        req.Headers.Authorization = new("Bearer", await f.DevTokenAsync(AnaSub, "vertice", "orbita-dev"));
        using var direct = await http.SendAsync(req);
        using var d = JsonDocument.Parse(await direct.Content.ReadAsStringAsync());
        Assert.Equal(d.RootElement.GetProperty("period").ToString(), a.RootElement.GetProperty("period").ToString());
        foreach (var limit in new[] { "quota", "team_cap" })
            Assert.Equal(d.RootElement.GetProperty(limit).GetProperty("limit_usd").GetDecimal(), a.RootElement.GetProperty(limit).GetProperty("limit_usd").GetDecimal());
    }

    [Fact]
    public async Task The_cost_of_a_review_shows_in_the_meter_of_the_user_who_made_it()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 100, quota: 50);
        using var f = Factory(BudgetConfig.OneUsdPerOutputToken().ToDictionary(kv => kv.Key, kv => (string?)(kv.Key.EndsWith("OutputPricePerMTok") ? "100" : kv.Value)));
        var env = new Dictionary<string, string?> { ["ORBITA_TOKEN"] = await f.DevTokenAsync(t.Sub(), t.Id, "orbita-dev") };

        var before = JsonDocument.Parse((await RunCli(f, new StubGit(""), env, "usage", "--json")).Out).RootElement.GetProperty("quota").GetProperty("spent_usd").GetDecimal();
        var review = await Review(f, "+x\n", env);
        var after = JsonDocument.Parse((await RunCli(f, new StubGit(""), env, "usage", "--json")).Out).RootElement;

        Assert.Equal(0, review.Code);
        Assert.Equal(0m, before);
        Assert.True(after.GetProperty("quota").GetProperty("spent_usd").GetDecimal() > 0);
        Assert.Equal(after.GetProperty("quota").GetProperty("spent_usd").GetDecimal(), after.GetProperty("team_cap").GetProperty("spent_usd").GetDecimal());
        Assert.Contains("gasto US$ 0.00", review.Err); // o medidor ao fim da revisão já traz o gasto dela
    }

    [Fact]
    public async Task An_unprovisioned_user_is_refused_before_the_provider_is_called()
    {
        using var f = Factory();
        var env = new Dictionary<string, string?> { ["ORBITA_TOKEN"] = await f.DevTokenAsync(Guid.NewGuid().ToString(), "vertice", "orbita-dev") };
        var calls = f.Simulated.Calls;

        var run = await Review(f, "+x\n", env);

        Assert.Equal(2, run.Code);
        Assert.Contains("não está cadastrado", run.Err);
        Assert.Equal(calls, f.Simulated.Calls);
    }

    [Fact]
    public async Task The_rate_limit_is_shown_with_how_long_to_wait()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 100, quota: 50);
        using var f = Factory(new() { ["Orbita:Limits:RequestsPerWindow"] = "1" });
        var env = new Dictionary<string, string?> { ["ORBITA_TOKEN"] = await f.DevTokenAsync(t.Sub(), t.Id, "orbita-dev") };

        var first = await Review(f, "+x\n", env);
        var second = await Review(f, "+x\n", env);

        Assert.Equal(0, first.Code);
        Assert.Equal(2, second.Code);
        Assert.Contains("Muitos Pedidos", second.Err);
        Assert.Matches(@"Espere \d+ s", second.Err);
    }

    [Fact]
    public async Task An_exhausted_budget_is_refused_with_a_clear_message_and_the_provider_is_not_called()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 1, quota: 1);
        using var f = Factory(BudgetConfig.OneUsdPerOutputToken()); // 1 USD por token de saída: a Reserva (max_tokens do agente) passa de 1 USD
        var env = new Dictionary<string, string?> { ["ORBITA_TOKEN"] = await f.DevTokenAsync(t.Sub(), t.Id, "orbita-dev") };
        var calls = f.Simulated.Calls;

        var run = await Review(f, "+x\n", env);

        Assert.Equal(2, run.Code);
        Assert.Contains("orçamento acabou", run.Err);
        Assert.Matches(@"request_id: \S+", run.Err);
        Assert.Equal(calls, f.Simulated.Calls);
    }

    [Fact]
    public async Task A_review_in_a_real_git_repository_sends_the_real_diff_and_a_missing_ref_is_refused()
    {
        var repo = Path.Combine(Path.GetTempPath(), "orbita-cli-repo-" + Guid.NewGuid().ToString("N"));
        _temp.Add(repo);
        Directory.CreateDirectory(repo);
        Git(repo, "init", "-q");
        File.WriteAllText(Path.Combine(repo, "Calc.cs"), "class Calc { }\n");
        Git(repo, "add", "."); Git(repo, "commit", "-q", "-m", "um");
        File.WriteAllText(Path.Combine(repo, "Calc.cs"), "class Calc { int Soma(int a, int b) => a + b; }\n");
        Git(repo, "commit", "-q", "-am", "dois");
        using var f = Factory();
        var calls = f.Simulated.Calls;

        var ok = await RunCli(f, new ProcessGit(), null, "review", "--repo", repo, "--diff", "HEAD~1");
        var missing = await RunCli(f, new ProcessGit(), null, "review", "--repo", repo, "--diff", "ref-que-nao-existe");
        var notRepo = await RunCli(f, new ProcessGit(), null, "review", "--repo", Path.GetTempPath(), "--diff", "HEAD");

        Assert.Equal(0, ok.Code);
        Assert.Contains(f.Simulated.LastTexts, t => t.Contains("Soma(int a, int b)"));
        Assert.Equal(1, f.Simulated.Calls - calls);
        Assert.Equal(1, missing.Code);
        Assert.Contains("ref-que-nao-existe", missing.Err);
        Assert.Equal(1, notRepo.Code);
    }

    private static void Git(string repo, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "-C", repo, "-c", "user.name=teste", "-c", "user.email=teste@example.com", "-c", "commit.gpgsign=false" }.Concat(args)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd(); var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)} falhou: {err}");
    }
}
