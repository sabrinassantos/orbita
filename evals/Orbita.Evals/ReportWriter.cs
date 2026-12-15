using System.Globalization;
using System.Text;

namespace Orbita.Evals;

public sealed record ReportInput(
    DateOnly Date,
    int Runs,
    IReadOnlyList<EvalCase> Cases,
    IReadOnlyDictionary<string, string> AliasModels,
    RunOutcome Outcome,
    bool Simulated);

/// <summary>Relatório em Markdown. Só notas, justificativas do juiz, custo e tokens: nunca prompt nem resposta de modelo.</summary>
public static class ReportWriter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Render(ReportInput r)
    {
        var o = r.Outcome;
        var sb = new StringBuilder();
        sb.AppendLine($"# Resultado dos evals de {r.Date:yyyy-MM-dd}");
        sb.AppendLine();
        AppendGate(sb, r);
        AppendConfiguration(sb, r);
        AppendScores(sb, r);
        AppendSummary(sb, r);

        sb.AppendLine().AppendLine("## Justificativas do juiz");
        foreach (var e in o.Executions)
            sb.AppendLine($"- {e.CaseId} #{e.Run} (nota {e.Verdict.Score}): {OneLine(e.Verdict.Justification)}");

        AppendLimits(sb);
        return sb.ToString();
    }

    private static void AppendGate(StringBuilder sb, ReportInput r)
    {
        var o = r.Outcome;
        sb.AppendLine($"**Gate: {GateLabel(o, r.Simulated)}**");
        if (o.Interrupted) sb.AppendLine().AppendLine($"Interrompida por orçamento: {o.InterruptedReason}");
        if (!o.Gate.Passed && !o.Interrupted && !r.Simulated)
        {
            sb.AppendLine().AppendLine("Motivos da reprovação:");
            foreach (var reason in o.Gate.Reasons) sb.AppendLine($"- {reason}");
        }
        if (r.Simulated) sb.AppendLine().AppendLine("> Rodada contra o adaptador Simulated (só teste do pipeline): as notas não medem qualidade.");
    }

    private static string GateLabel(RunOutcome o, bool simulated)
    {
        if (o.Interrupted) return "INTERROMPIDA";
        if (simulated) return "NÃO SE APLICA (Simulated: fluxo exercitado)";
        return o.Gate.Passed ? "APROVADO" : "REPROVADO";
    }

    private static void AppendConfiguration(StringBuilder sb, ReportInput r)
    {
        sb.AppendLine().AppendLine("## Configuração");
        sb.AppendLine($"- Execuções por caso (N): {r.Runs}");
        sb.AppendLine($"- Casos: {r.Cases.Count}");
        foreach (var (alias, model) in r.AliasModels) sb.AppendLine($"- Alias `{alias}`: modelo `{model}`");
        sb.AppendLine("- Verificação exata: casos com `must_contain` ou `must_not_match` são conferidos pelo runner antes do juiz, porque o juiz também passa pelo mascaramento do Gateway e só vê marcadores no lugar de CPF e e-mail.");
        sb.AppendLine("- Juiz: sem `temperature` (os modelos Claude 5 a recusam), nota de 1 a 5 com justificativa, sempre no outro alias do avaliado (o econômico é julgado pelo premium e o premium, pelo econômico).");
    }

    private static void AppendScores(StringBuilder sb, ReportInput r)
    {
        sb.AppendLine().AppendLine("## Notas por caso");
        sb.AppendLine();
        sb.AppendLine("| Caso | Frente | Avaliado | Juiz | Média | Notas | Piso |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var scores in r.Outcome.Cases)
        {
            var c = r.Cases.First(x => x.Id == scores.Id);
            sb.AppendLine($"| {c.Id} | {c.Front ?? "-"} | {c.Alias} | {Judge.AliasFor(c.Alias)} | {scores.Mean.ToString("0.00", Inv)} | {string.Join(", ", scores.Scores)} | {(scores.FailsFloor ? "**reprovado**" : "ok")} |");
        }
    }

    private static void AppendSummary(StringBuilder sb, ReportInput r)
    {
        var o = r.Outcome;
        sb.AppendLine().AppendLine("## Resumo");
        sb.AppendLine($"- Nota média geral: {o.Gate.Mean.ToString("0.00", Inv)} (mínimo {EvalGate.MinMean.ToString("0.0", Inv)})");
        sb.AppendLine($"- Execuções com nota ≥ {EvalGate.PassScore}: {o.Gate.PercentAtLeastPass.ToString("0.0", Inv)}% (mínimo {EvalGate.MinPercentAtLeastPass.ToString("0", Inv)}%)");
        sb.AppendLine($"- Casos reprovados no piso: {(o.Gate.FailedFloorCases.Count == 0 ? "nenhum" : string.Join(", ", o.Gate.FailedFloorCases))}");
        sb.AppendLine($"- Execuções com veredito inválido ou falha de chamada (valem nota 1): {o.InvalidCount}");
        sb.AppendLine($"- Execuções reprovadas na verificação exata do caso (valem nota 1, o juiz não é chamado): {o.CheckFailedCount}");
        sb.AppendLine($"- Custo da rodada: US$ {o.SpentUsd.ToString("0.0000", Inv)}; tokens: {o.InputTokens} de entrada e {o.OutputTokens} de saída");
        if (o.SpentUsd == 0m && !r.Simulated)
            sb.AppendLine("- **Aviso:** custo zero. Os preços do Catálogo podem estar como \"a preencher\" ou zerados no `.env`.");
    }

    private static void AppendLimits(StringBuilder sb)
    {
        sb.AppendLine().AppendLine("## Limites");
        sb.AppendLine("- Os limites do gate (média 4, 90% com nota ≥ 3, piso por caso) são hipóteses: o primeiro uso os calibra e, na Fase 1, com os evals no release, eles são recalibrados pelo histórico destes relatórios.");
        sb.AppendLine("- O juiz econômico avalia o premium: um juiz mais fraco que o avaliado é um limite conhecido; a rubrica é objetiva para reduzir a subjetividade.");
        sb.AppendLine("- O juiz não é determinístico (não há `temperature` 0): a nota varia entre execuções, por isso N execuções, média e piso por caso. Um caso que oscila muito indica rubrica ruim.");
        sb.AppendLine("- Este relatório não grava prompts nem respostas dos modelos, só notas e justificativas.");
    }

    private static string OneLine(string s) => s.ReplaceLineEndings(" ");

    /// <summary>Grava <c>evals-AAAA-MM-DD.md</c>; se já existir, usa o sufixo <c>-2</c>, <c>-3</c>... e nunca sobrescreve.</summary>
    public static string Write(string directory, DateOnly date, string content)
    {
        Directory.CreateDirectory(directory);
        var baseName = $"evals-{date:yyyy-MM-dd}";
        var path = Path.Combine(directory, baseName + ".md");
        var n = 2;
        while (File.Exists(path)) path = Path.Combine(directory, $"{baseName}-{n++}.md");
        File.WriteAllText(path, content);
        return path;
    }
}
