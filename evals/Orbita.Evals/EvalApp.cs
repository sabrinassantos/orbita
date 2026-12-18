namespace Orbita.Evals;

/// <summary>Ponto de entrada testável: configuração por variáveis de ambiente, nada de estado global.</summary>
public static class EvalApp
{
    public const int Passed = 0, GateFailed = 1, Interrupted = 2, InvalidConfig = 3;

    public static async Task<int> RunAsync(string[] args, Func<string, string?> env, HttpClient http, TextWriter output, DateOnly? today = null)
    {
        void Log(string m) => output.WriteLine(m);
        try
        {
            var allowSimulated = args.Contains("--allow-simulated") || env("EVALS_ALLOW_SIMULATED") == "true";
            var refusal = ProviderGuard.Check(env, allowSimulated);
            if (refusal is not null) { Log(refusal); return InvalidConfig; }

            var runs = 3;
            if (env("EVALS_RUNS") is { Length: > 0 } rawRuns && (!int.TryParse(rawRuns, out runs) || runs < 1))
                throw new EvalConfigException($"EVALS_RUNS inválido: '{rawRuns}'. Use um inteiro maior ou igual a 1.");

            var casesDir = env("EVALS_CASES_DIR") ?? Path.Combine("evals", "cases");
            var resultsDir = env("EVALS_RESULTS_DIR") ?? Path.Combine("docs", "resultados");
#pragma warning disable S1075 // Padrão de desenvolvimento: o Gateway local do compose; GATEWAY_URL o substitui.
            var baseUrl = env("GATEWAY_URL") ?? "http://127.0.0.1:8080";
#pragma warning restore S1075

            var cases = CaseLoader.Load(casesDir);

            var gateway = new GatewayClient(http, baseUrl, tenant: env("EVALS_TENANT"), userSub: env("EVALS_USER_SUB"));
            await gateway.WaitReadyAsync(TimeSpan.FromSeconds(60));
            await gateway.AuthenticateAsync();
            var visible = await gateway.ListModelsAsync();
            var unavailable = cases.FirstOrDefault(c => !visible.Contains(c.Alias) || !visible.Contains(Judge.AliasFor(c.Alias)));
            if (unavailable is not null)
                throw new EvalConfigException($"Caso {unavailable.Id}: o Gateway não oferece o alias {unavailable.Alias} ou o do juiz ao Usuário Evals.");

            Log($"Rodada: {cases.Count} casos × {runs} execuções, pelo Gateway em {baseUrl}.");
            var outcome = await new EvalRunner(gateway, cases, runs, Log).RunAsync();

            var models = new Dictionary<string, string>
            {
                [Aliases.Economico] = env("ORBITA_ECONOMICO_MODEL") ?? "(não informado)",
                [Aliases.Premium] = env("ORBITA_PREMIUM_MODEL") ?? "(não informado)",
            };
            var date = today ?? DateOnly.FromDateTime(DateTime.Now);
            // Só conta como simulada a rodada cujos dois aliases estão no Simulated: com provedor real o gate vale, mesmo com a flag ligada.
            var simulatedRun = allowSimulated && ProviderGuard.IsSimulatedSetup(env);
            var report = ReportWriter.Render(new ReportInput(date, runs, cases, models, outcome, simulatedRun));
            var path = ReportWriter.Write(resultsDir, date, report);

            if (simulatedRun && !outcome.Interrupted)
            {
                // Contra o Simulated o juiz não devolve veredito: o gate não se aplica. O fluxo foi exercitado e isso basta.
                Log("Fluxo exercitado no Simulated (gate não se aplica: as notas não medem qualidade).");
                Log($"Relatório: {path}");
                return Passed;
            }

            var gateStatus = GateStatus(outcome);
            Log($"Nota média {outcome.Gate.Mean:0.00}; {outcome.Gate.PercentAtLeastPass:0.0}% com nota ≥ 3; gate {gateStatus}.");
            Log($"Relatório: {path}");
            return outcome.ExitCode;
        }
        catch (EvalConfigException ex)
        {
            Log("Configuração inválida: " + ex.Message);
            return InvalidConfig;
        }
    }

    private static string GateStatus(RunOutcome outcome)
    {
        if (outcome.Interrupted) return "interrompido";
        return outcome.Gate.Passed ? "aprovado" : "reprovado";
    }
}
