using Orbita.Evals;
using Orbita.Gateway.UnitTests.Evals;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>
/// O ponto de entrada do runner (<see cref="EvalApp"/>) com o Gateway de mentira, lendo os casos reais do repositório e gravando o relatório
/// em disco. Tem I/O, então fica aqui, e não nos testes unitários.
/// </summary>
public class EvalAppTests : IDisposable
{
    private readonly string _results = Path.Combine(Path.GetTempPath(), "orbita-app-" + Guid.NewGuid().ToString("N"));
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

    /// <summary>Gateway de mentira cujas respostas trazem os valores que o caso de PII exige de volta.</summary>
    private static FakeGateway Fake() => new() { AnswerFor = _ => "Cadastro de 529.982.247-25 (ana.souza@example.com) confirmado." };

    private Func<string, string?> Env(Dictionary<string, string?>? extra = null)
    {
        var vars = new Dictionary<string, string?>
        {
            ["ORBITA_ECONOMICO_PROVIDER"] = "anthropic",
            ["ORBITA_PREMIUM_PROVIDER"] = "anthropic",
            ["ORBITA_ECONOMICO_MODEL"] = "claude-haiku-5-5",
            ["ORBITA_PREMIUM_MODEL"] = "claude-sonnet-5-5",
            ["EVALS_CASES_DIR"] = CasesDir(),
            ["EVALS_RESULTS_DIR"] = _results,
            ["GATEWAY_URL"] = "http://gateway.test",
        };
        if (extra is not null) foreach (var (k, v) in extra) vars[k] = v;
        return k => vars.GetValueOrDefault(k);
    }

    [Fact]
    public async Task The_simulated_is_refused_before_any_request()
    {
        var fake = Fake();
        var code = await EvalApp.RunAsync([], Env(new() { ["ORBITA_ECONOMICO_PROVIDER"] = "simulated" }), new HttpClient(fake), new StringWriter());

        Assert.Equal(EvalApp.InvalidConfig, code);
        Assert.Empty(fake.Requests);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("-2")]
    public async Task An_invalid_runs_value_is_refused(string runs)
    {
        var fake = Fake();
        var output = new StringWriter();
        var code = await EvalApp.RunAsync([], Env(new() { ["EVALS_RUNS"] = runs }), new HttpClient(fake), output);

        Assert.Equal(EvalApp.InvalidConfig, code);
        Assert.Contains("EVALS_RUNS", output.ToString());
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task A_full_round_writes_the_report_and_exits_zero_when_approved()
    {
        var fake = Fake();
        var output = new StringWriter();
        var code = await EvalApp.RunAsync([], Env(new() { ["EVALS_RUNS"] = "2" }), new HttpClient(fake), output, new DateOnly(2026, 12, 14));

        Assert.Equal(EvalApp.Passed, code);
        Assert.Equal(6 * 2 * 2, fake.MessageCalls);
        var file = Assert.Single(Directory.GetFiles(_results));
        Assert.Equal("evals-2026-12-14.md", Path.GetFileName(file));
        Assert.Contains("APROVADO", File.ReadAllText(file));
        Assert.Contains("claude-haiku-5-5", File.ReadAllText(file));
    }

    [Fact]
    public async Task A_failing_gate_exits_one_and_still_writes_the_report()
    {
        var fake = Fake();
        fake.VerdictFor = _ => """{"score":2,"justification":"fraco"}""";
        var code = await EvalApp.RunAsync([], Env(new() { ["EVALS_RUNS"] = "1" }), new HttpClient(fake), new StringWriter());

        Assert.Equal(EvalApp.GateFailed, code);
        Assert.Contains("REPROVADO", File.ReadAllText(Assert.Single(Directory.GetFiles(_results))));
    }

    [Fact]
    public async Task A_budget_interruption_exits_two()
    {
        var fake = Fake();
        fake.BudgetExceededFromCall = 4;
        var code = await EvalApp.RunAsync([], Env(new() { ["EVALS_RUNS"] = "1" }), new HttpClient(fake), new StringWriter());

        Assert.Equal(EvalApp.Interrupted, code);
        Assert.Contains("INTERROMPIDA", File.ReadAllText(Assert.Single(Directory.GetFiles(_results))));
    }

    [Fact]
    public async Task The_simulated_flag_runs_the_round_and_marks_the_report()
    {
        var fake = Fake();
        var code = await EvalApp.RunAsync(["--allow-simulated"], Env(new() { ["ORBITA_ECONOMICO_PROVIDER"] = "simulated", ["ORBITA_PREMIUM_PROVIDER"] = "simulated", ["EVALS_RUNS"] = "1" }),
            new HttpClient(fake), new StringWriter());

        Assert.Equal(EvalApp.Passed, code);
        Assert.Contains("não medem qualidade", File.ReadAllText(Assert.Single(Directory.GetFiles(_results))));
    }

    [Fact]
    public async Task A_case_whose_alias_the_gateway_does_not_offer_is_a_config_error()
    {
        var fake = new FakeGateway { Models = ["orbita-auto", "orbita-economico"] };
        var code = await EvalApp.RunAsync([], Env(new() { ["EVALS_RUNS"] = "1" }), new HttpClient(fake), new StringWriter());

        Assert.Equal(EvalApp.InvalidConfig, code);
        Assert.Equal(0, fake.MessageCalls);
    }
}
