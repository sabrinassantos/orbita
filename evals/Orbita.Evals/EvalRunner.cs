namespace Orbita.Evals;

public sealed record ExecutionResult(string CaseId, int Run, Verdict Verdict);

public sealed record RunOutcome(
    IReadOnlyList<CaseScores> Cases,
    IReadOnlyList<ExecutionResult> Executions,
    GateResult Gate,
    string? InterruptedReason,
    long InputTokens,
    long OutputTokens,
    decimal SpentUsd)
{
    public bool Interrupted => InterruptedReason is not null;
    public int InvalidCount => Executions.Count(e => e.Verdict.Status is ExecutionStatus.InvalidVerdict or ExecutionStatus.CallFailed);
    public int CheckFailedCount => Executions.Count(e => e.Verdict.Status == ExecutionStatus.CheckFailed);

    public int ExitCode
    {
        get
        {
            if (Interrupted) return 2;
            return Gate.Passed ? 0 : 1;
        }
    }
}

/// <summary>Roda cada caso N vezes pelo Gateway e pede a nota ao juiz. Nunca registra prompt nem resposta: só id, execução e nota.</summary>
public sealed class EvalRunner(GatewayClient gateway, IReadOnlyList<EvalCase> cases, int runs, Action<string> log)
{
    public async Task<RunOutcome> RunAsync(CancellationToken ct = default)
    {
        var before = await gateway.TeamSpentUsdAsync(ct);
        var executions = new List<ExecutionResult>();
        long input = 0, output = 0;
        string? interrupted = null;

        try
        {
            foreach (var c in cases)
            {
                for (var run = 1; run <= runs; run++)
                {
                    ct.ThrowIfCancellationRequested();
                    var verdict = await ExecuteAsync(c, tokens => { input += tokens.in_; output += tokens.out_; }, ct);
                    executions.Add(new ExecutionResult(c.Id, run, verdict));
                    log($"{c.Id} #{run}: nota {verdict.Score}{(verdict.Status == ExecutionStatus.Ok ? "" : " (" + Describe(verdict.Status) + ")")}");
                }
            }
        }
        catch (BudgetExceededException ex)
        {
            interrupted = ex.Message;
            log("Rodada interrompida por orçamento.");
        }

        var perCase = cases
            .Select(c => new CaseScores(c.Id, executions.Where(e => e.CaseId == c.Id).Select(e => e.Verdict.Score).ToList()))
            .Where(c => c.Scores.Count > 0)
            .ToList();

        var after = await gateway.TeamSpentUsdAsync(ct);
        return new RunOutcome(perCase, executions, EvalGate.Evaluate(perCase), interrupted, input, output, after - before);
    }

    private async Task<Verdict> ExecuteAsync(EvalCase c, Action<(long in_, long out_)> addTokens, CancellationToken ct)
    {
        string answer;
        try
        {
            var a = await gateway.SendAsync(c.Alias, c.System, c.Prompt, c.MaxTokens, ct);
            addTokens((a.InputTokens, a.OutputTokens));
            answer = a.Text;
        }
        catch (CallFailedException ex)
        {
            return new Verdict(1, "Falha na chamada do caso: " + ex.Message, ExecutionStatus.CallFailed);
        }

        if (ExactChecks.Failure(c, answer) is { } failure)
            return new Verdict(1, "Verificação exata falhou: " + failure + ".", ExecutionStatus.CheckFailed);

        try
        {
            var j = await gateway.SendAsync(Judge.AliasFor(c.Alias), Judge.SystemPrompt, Judge.BuildPrompt(c, answer), Judge.MaxTokens, ct);
            addTokens((j.InputTokens, j.OutputTokens));
            var verdict = Judge.Parse(j.Text);
            return verdict.Status == ExecutionStatus.InvalidVerdict && j.StopReason == "max_tokens"
                ? verdict with { Justification = verdict.Justification + " Resposta do juiz truncada por max_tokens." }
                : verdict;
        }
        catch (CallFailedException ex)
        {
            return new Verdict(1, "Falha na chamada do juiz: " + ex.Message, ExecutionStatus.CallFailed);
        }
    }

    private static string Describe(ExecutionStatus s) => s switch
    {
        ExecutionStatus.InvalidVerdict => "veredito inválido",
        ExecutionStatus.CheckFailed => "verificação exata falhou",
        _ => "falha de chamada",
    };
}
