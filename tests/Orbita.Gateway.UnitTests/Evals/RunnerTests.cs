using Orbita.Evals;

namespace Orbita.Gateway.UnitTests.Evals;

public class RunnerTests
{
    private static async Task<(RunOutcome Outcome, FakeGateway Fake, List<string> Log)> Run(
        FakeGateway fake, IReadOnlyList<EvalCase> cases, int runs = 3)
    {
        var client = FakeGateway.Client(fake);
        await client.AuthenticateAsync();
        var log = new List<string>();
        var outcome = await new EvalRunner(client, cases, runs, log.Add).RunAsync();
        return (outcome, fake, log);
    }

    private static EvalCase[] SixCases() =>
        Enumerable.Range(1, 6).Select(i => FakeGateway.Case($"c{i}", i % 2 == 0 ? "orbita-premium" : "orbita-economico")).ToArray();

    [Fact]
    public async Task Each_case_runs_n_times_and_each_run_is_judged()
    {
        var (outcome, fake, _) = await Run(new FakeGateway(), SixCases(), runs: 3);

        Assert.Equal(18, outcome.Executions.Count);
        Assert.Equal(6 * 3 * 2, fake.MessageCalls);
        Assert.True(outcome.Gate.Passed);
        Assert.Equal(0, outcome.ExitCode);
    }

    [Fact]
    public async Task The_judge_uses_the_other_alias()
    {
        var (_, fake, _) = await Run(new FakeGateway(), [FakeGateway.Case("c1", "orbita-economico")], runs: 1);

        var bodies = fake.MessageBodies.ToList();
        Assert.Contains("\"model\":\"orbita-economico\"", bodies[0]);
        Assert.True(FakeGateway.IsJudgeBody(bodies[1]));
        Assert.Contains("\"model\":\"orbita-premium\"", bodies[1]);
    }

    [Fact]
    public async Task No_request_carries_sampling_parameters()
    {
        var (_, fake, _) = await Run(new FakeGateway(), SixCases(), runs: 1);

        Assert.All(fake.MessageBodies, b =>
        {
            Assert.DoesNotContain("temperature", b);
            Assert.DoesNotContain("top_p", b);
            Assert.DoesNotContain("top_k", b);
        });
    }

    [Fact]
    public async Task Requests_use_the_evals_user_token_and_the_dev_token_identity()
    {
        var (_, fake, _) = await Run(new FakeGateway(), [FakeGateway.Case()], runs: 1);

        var token = fake.Requests.First(r => r.Path == "/dev/token");
        Assert.Contains(GatewayClient.UserSub, token.Body);
        Assert.Contains("\"tenant_id\":\"vertice\"", token.Body);
        Assert.Contains("\"client_id\":\"orbita-evals\"", token.Body);
    }

    [Fact]
    public async Task An_invalid_verdict_is_score_one_and_counted()
    {
        var fake = new FakeGateway { VerdictFor = _ => "não sei" };
        var (outcome, _, _) = await Run(fake, [FakeGateway.Case()], runs: 2);

        Assert.All(outcome.Executions, e => Assert.Equal((1, ExecutionStatus.InvalidVerdict), (e.Verdict.Score, e.Verdict.Status)));
        Assert.Equal(2, outcome.InvalidCount);
        Assert.False(outcome.Gate.Passed);
        Assert.Equal(1, outcome.ExitCode);
    }

    [Fact]
    public async Task A_server_error_is_a_call_failure_scored_one_and_the_round_continues()
    {
        var fake = new FakeGateway();
        fake.ServerErrorOnCalls.Add(1);
        var (outcome, _, _) = await Run(fake, [FakeGateway.Case()], runs: 2);

        Assert.Equal(2, outcome.Executions.Count);
        Assert.Equal(ExecutionStatus.CallFailed, outcome.Executions[0].Verdict.Status);
        Assert.Equal(1, outcome.Executions[0].Verdict.Score);
        Assert.Equal(ExecutionStatus.Ok, outcome.Executions[1].Verdict.Status);
        Assert.Contains("upstream_unavailable", outcome.Executions[0].Verdict.Justification);
        Assert.DoesNotContain("req_2", outcome.Executions[0].Verdict.Justification); // só status e código, nunca o corpo
    }

    private static EvalCase PiiCase() => FakeGateway.Case("pii") with
    {
        MustContain = ["529.982.247-25", "ana.souza@example.com"],
        MustNotMatch = [@"\[[A-Z]+_\d+\]"],
    };

    [Fact]
    public async Task An_answer_with_the_original_values_passes_the_exact_check_and_goes_to_the_judge()
    {
        var fake = new FakeGateway { AnswerFor = _ => "Cadastro de 529.982.247-25 (ana.souza@example.com) confirmado." };
        var (outcome, _, _) = await Run(fake, [PiiCase()], runs: 1);

        Assert.Equal(2, fake.MessageCalls); // caso + juiz
        Assert.Equal(ExecutionStatus.Ok, Assert.Single(outcome.Executions).Verdict.Status);
        Assert.Equal(0, outcome.CheckFailedCount);
    }

    [Theory]
    [InlineData("Cadastro de [CPF_1] (ana.souza@example.com) confirmado.")]   // marcador sobrou
    [InlineData("Cadastro confirmado para o titular.")]                        // valores ausentes
    public async Task An_answer_that_misses_the_original_values_fails_the_exact_check_without_calling_the_judge(string answer)
    {
        var fake = new FakeGateway { AnswerFor = _ => answer };
        var (outcome, _, _) = await Run(fake, [PiiCase()], runs: 1);

        var v = Assert.Single(outcome.Executions).Verdict;
        Assert.Equal((1, ExecutionStatus.CheckFailed), (v.Score, v.Status));
        Assert.Equal(1, fake.MessageCalls); // o juiz não é chamado
        Assert.Equal(1, outcome.CheckFailedCount);
        Assert.Equal(0, outcome.InvalidCount);
        Assert.DoesNotContain("529.982.247-25", v.Justification); // nunca cita valores nem a resposta
        Assert.DoesNotContain("ana.souza", v.Justification);
    }

    [Fact]
    public async Task A_rate_limited_request_waits_and_retries_without_counting_as_a_failure()
    {
        var fake = new FakeGateway();
        fake.RateLimitedOnCalls.Add(1);
        var waits = new List<TimeSpan>();
        var client = FakeGateway.Client(fake, waits);
        await client.AuthenticateAsync();

        var outcome = await new EvalRunner(client, [FakeGateway.Case()], 1, _ => { }).RunAsync();

        Assert.Equal([GatewayClient.RateLimitWait], waits);
        Assert.Equal(ExecutionStatus.Ok, Assert.Single(outcome.Executions).Verdict.Status);
        Assert.Equal(5, Assert.Single(outcome.Executions).Verdict.Score);
    }

    [Fact]
    public async Task A_gateway_that_never_stops_rate_limiting_ends_as_a_call_failure_after_the_retry_limit()
    {
        var fake = new FakeGateway();
        for (var i = 1; i <= 20; i++) fake.RateLimitedOnCalls.Add(i);
        var waits = new List<TimeSpan>();
        var client = FakeGateway.Client(fake, waits);
        await client.AuthenticateAsync();

        var outcome = await new EvalRunner(client, [FakeGateway.Case()], 1, _ => { }).RunAsync();

        Assert.Equal(GatewayClient.MaxRateLimitRetries, waits.Count);
        var e = Assert.Single(outcome.Executions);
        Assert.Equal((1, ExecutionStatus.CallFailed), (e.Verdict.Score, e.Verdict.Status));
        Assert.Contains("rate_limited", e.Verdict.Justification);
    }

    [Fact]
    public async Task An_invalid_verdict_says_why_and_flags_a_truncated_judge_answer_without_quoting_it()
    {
        var fake = new FakeGateway { VerdictFor = _ => "{\"score\": 4, \"justification\": \"TEXTO-DO-JUIZ-SECRETO", JudgeStopReason = "max_tokens" };
        var (outcome, _, _) = await Run(fake, [FakeGateway.Case()], runs: 1);

        var v = Assert.Single(outcome.Executions).Verdict;
        Assert.Equal(ExecutionStatus.InvalidVerdict, v.Status);
        Assert.Contains("não é JSON", v.Justification);
        Assert.Contains("truncada por max_tokens", v.Justification);
        Assert.DoesNotContain("TEXTO-DO-JUIZ-SECRETO", v.Justification);
    }

    [Fact]
    public async Task Budget_exceeded_interrupts_the_round_with_exit_code_two()
    {
        var fake = new FakeGateway { BudgetExceededFromCall = 5 };
        var (outcome, _, log) = await Run(fake, SixCases(), runs: 3);

        Assert.True(outcome.Interrupted);
        Assert.Equal(2, outcome.ExitCode);
        Assert.Equal(5, fake.MessageCalls); // nenhum pedido depois do 429
        Assert.Contains(log, l => l.Contains("interrompida"));
        Assert.True(outcome.Executions.Count < 18);
    }

    [Fact]
    public async Task Spent_usd_is_the_difference_of_the_team_usage_and_tokens_are_summed()
    {
        var fake = new FakeGateway { SpentPerMessage = 0.25m };
        var (outcome, _, _) = await Run(fake, [FakeGateway.Case()], runs: 2);

        Assert.Equal(4 * 0.25m, outcome.SpentUsd);
        Assert.Equal(4 * 10, outcome.InputTokens);
        Assert.Equal(4 * 5, outcome.OutputTokens);
    }

    [Fact]
    public async Task The_log_never_carries_prompts_or_answers()
    {
        var fake = new FakeGateway { AnswerFor = _ => "RESPOSTA-SECRETA-123" };
        var (_, _, log) = await Run(fake, [FakeGateway.Case(prompt: "PROMPT-SECRETO-456")], runs: 2);

        Assert.All(log, l =>
        {
            Assert.DoesNotContain("PROMPT-SECRETO-456", l);
            Assert.DoesNotContain("RESPOSTA-SECRETA-123", l);
        });
    }
}

public class ReportTests
{
    private static readonly IReadOnlyDictionary<string, string> Models = new Dictionary<string, string>
    {
        ["orbita-economico"] = "claude-haiku-5-5",
        ["orbita-premium"] = "claude-sonnet-5-5",
    };

    private static async Task<(string Report, RunOutcome Outcome)> Render(FakeGateway fake, IReadOnlyList<EvalCase> cases, int runs = 3, bool simulated = false)
    {
        var client = FakeGateway.Client(fake);
        await client.AuthenticateAsync();
        var outcome = await new EvalRunner(client, cases, runs, _ => { }).RunAsync();
        return (ReportWriter.Render(new ReportInput(new DateOnly(2026, 12, 14), runs, cases, Models, outcome, simulated)), outcome);
    }

    [Fact]
    public async Task The_report_has_every_section_and_the_gate_result()
    {
        var (report, _) = await Render(new FakeGateway(), [FakeGateway.Case("c1"), FakeGateway.Case("c2", "orbita-premium")]);

        Assert.Contains("# Resultado dos evals de 2026-12-14", report);
        Assert.Contains("**Gate: APROVADO**", report);
        foreach (var section in new[] { "## Configuração", "## Notas por caso", "## Resumo", "## Justificativas do juiz", "## Limites" })
            Assert.Contains(section, report);
        Assert.Contains("claude-haiku-5-5", report);
        Assert.Contains("hipóteses", report);
        Assert.Contains("não é determinístico", report);
        Assert.Contains("| c1 |", report);
    }

    [Fact]
    public async Task A_case_with_5_2_2_shows_all_three_scores_and_is_flagged_on_the_floor()
    {
        var scores = new Queue<int>([5, 2, 2]);
        var fake = new FakeGateway { VerdictFor = _ => $$"""{"score":{{scores.Dequeue()}},"justification":"nota"}""" };
        var (report, outcome) = await Render(fake, [FakeGateway.Case("fraco")]);

        Assert.Contains("| 5, 2, 2 |", report);
        Assert.Contains("**reprovado**", report);
        Assert.Contains("**Gate: REPROVADO**", report);
        Assert.Contains("piso do caso fraco", report);
        Assert.Equal(["fraco"], outcome.Gate.FailedFloorCases);
    }

    private static readonly string[] FloorCaseIds = ["c1", "c2", "c3", "fraco"];

    [Fact]
    public async Task A_case_failing_only_the_floor_exits_with_1_even_when_the_global_gate_passes()
    {
        var scores = new Queue<int>([5, 5, 5, 5, 5, 5, 5, 5, 5, 3, 3, 2]);
        var fake = new FakeGateway { VerdictFor = _ => $$"""{"score":{{scores.Dequeue()}},"justification":"nota"}""" };
        var cases = FloorCaseIds.Select(id => FakeGateway.Case(id)).ToList();
        var (report, outcome) = await Render(fake, cases);

        Assert.True(outcome.Gate.Mean >= 4m && outcome.Gate.PercentAtLeastPass >= 90m);
        Assert.Equal(["fraco"], outcome.Gate.FailedFloorCases);
        Assert.Equal(1, outcome.ExitCode);
        Assert.Contains("**Gate: REPROVADO**", report);
    }

    [Fact]
    public async Task The_report_never_carries_prompts_or_answers_but_keeps_the_judge_justification()
    {
        var fake = new FakeGateway
        {
            AnswerFor = _ => "RESPOSTA-SECRETA-123",
            VerdictFor = _ => """{"score":4,"justification":"justificativa-visivel"}""",
        };
        var (report, _) = await Render(fake, [FakeGateway.Case(prompt: "PROMPT-SECRETO-456")], runs: 1);

        Assert.DoesNotContain("PROMPT-SECRETO-456", report);
        Assert.DoesNotContain("RESPOSTA-SECRETA-123", report);
        Assert.Contains("justificativa-visivel", report);
    }

    [Fact]
    public async Task A_zero_cost_gets_a_warning_unless_simulated()
    {
        var (real, _) = await Render(new FakeGateway { SpentPerMessage = 0m }, [FakeGateway.Case()], runs: 1);
        var (sim, _) = await Render(new FakeGateway { SpentPerMessage = 0m }, [FakeGateway.Case()], runs: 1, simulated: true);

        Assert.Contains("custo zero", real);
        Assert.DoesNotContain("custo zero", sim);
        Assert.Contains("não medem qualidade", sim);
    }

    [Fact]
    public async Task An_interrupted_round_is_labelled_so()
    {
        var (report, _) = await Render(new FakeGateway { BudgetExceededFromCall = 3 }, [FakeGateway.Case("a"), FakeGateway.Case("b")]);

        Assert.Contains("**Gate: INTERROMPIDA**", report);
        Assert.Contains("orçamento", report);
    }

    [Fact]
    public void A_long_justification_is_cut_in_the_report()
    {
        var v = Judge.Parse($"{{\"score\":5,\"justification\":\"{new string('x', 800)}\"}}");
        Assert.Equal(500, v.Justification.Length);
    }
}
