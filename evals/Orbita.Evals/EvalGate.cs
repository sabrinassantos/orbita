namespace Orbita.Evals;

/// <summary>Notas das execuções de um caso.</summary>
public sealed record CaseScores(string Id, IReadOnlyList<int> Scores)
{
    public decimal Mean => Scores.Count == 0 ? 0m : (decimal)Scores.Sum() / Scores.Count;
    public int BelowPass => Scores.Count(s => s < EvalGate.PassScore);

    /// <summary>Piso: média do caso abaixo de 3, ou mais da metade das execuções abaixo de 3.</summary>
    public bool FailsFloor => Scores.Count > 0 && (Mean < EvalGate.PassScore || BelowPass * 2 > Scores.Count);
}

public sealed record GateResult(
    decimal Mean,
    decimal PercentAtLeastPass,
    IReadOnlyList<string> FailedFloorCases,
    IReadOnlyList<string> Reasons)
{
    public bool Passed => Reasons.Count == 0;
}

/// <summary>Gate de aprovação. Os limites são hipóteses a calibrar na Fase 1 com o histórico dos relatórios.</summary>
public static class EvalGate
{
    public const decimal MinMean = 4m;
    public const decimal MinPercentAtLeastPass = 90m;
    public const int PassScore = 3;

    public static GateResult Evaluate(IReadOnlyList<CaseScores> cases)
    {
        var all = cases.SelectMany(c => c.Scores).ToList();
        if (all.Count == 0) return new GateResult(0m, 0m, [], ["sem execuções"]);

        var mean = (decimal)all.Sum() / all.Count;
        var percent = 100m * all.Count(s => s >= PassScore) / all.Count;
        var floor = cases.Where(c => c.FailsFloor).Select(c => c.Id).ToList();

        var reasons = new List<string>();
        if (mean < MinMean) reasons.Add($"média global {mean:0.00} abaixo de {MinMean:0.0}");
        if (percent < MinPercentAtLeastPass) reasons.Add($"{percent:0.0}% das execuções com nota ≥ {PassScore}, abaixo de {MinPercentAtLeastPass:0}%");
        reasons.AddRange(floor.Select(id => $"piso do caso {id}"));
        return new GateResult(mean, percent, floor, reasons);
    }
}
