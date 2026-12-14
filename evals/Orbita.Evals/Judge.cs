using System.Text.Json;
using System.Text.RegularExpressions;

namespace Orbita.Evals;

public enum ExecutionStatus { Ok, InvalidVerdict, CallFailed, CheckFailed }

/// <summary>Nota de uma execução. Veredito inválido e falha de chamada valem nota 1 e aparecem no relatório.</summary>
public sealed record Verdict(int Score, string Justification, ExecutionStatus Status);

public static partial class Judge
{
    public const int MaxJustificationLength = 500;
    /// <summary>Folgado: os modelos 5.5 pensam por padrão e o raciocínio conta em <c>max_tokens</c>.</summary>
    public const int MaxTokens = 2000;

    public const string SystemPrompt =
        "Você é um avaliador rigoroso e objetivo. Compare a RESPOSTA com a RUBRICA e dê uma nota inteira de 1 a 5 " +
        "(1 = falha total, 3 = atende parcialmente, 5 = atende todos os critérios). Julgue só pelos critérios da rubrica. " +
        "Responda SOMENTE com um JSON no formato {\"score\": <1 a 5>, \"justification\": \"<até duas frases>\"}, sem mais nenhum texto.";

    /// <summary>O juiz usa o outro alias: o econômico é julgado pelo premium, e o resto pelo econômico.</summary>
    public static string AliasFor(string evaluatedAlias) =>
        evaluatedAlias == Aliases.Economico ? Aliases.Premium : Aliases.Economico;

    public static string BuildPrompt(EvalCase c, string answer) =>
        $"""
        <tarefa>
        {(string.IsNullOrWhiteSpace(c.System) ? "" : c.System + "\n")}{c.Prompt}
        </tarefa>

        <rubrica>
        {string.Join("\n", c.Rubric.Select(r => "- " + r))}
        </rubrica>

        <resposta>
        {answer}
        </resposta>
        """;

    [GeneratedRegex(@"^\s*```(?:json)?\s*(?<body>.*?)\s*```\s*$", RegexOptions.Singleline)]
    private static partial Regex Fence();

    public static Verdict Parse(string? text)
    {
        static Verdict Invalid(string reason) => new(1, "Veredito inválido do juiz: " + reason + ".", ExecutionStatus.InvalidVerdict);
        if (string.IsNullOrWhiteSpace(text)) return Invalid("resposta vazia");

        var body = text.Trim();
        var fence = Fence().Match(body);
        if (fence.Success) body = fence.Groups["body"].Value;

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Invalid("não é um objeto JSON");
            if (!root.TryGetProperty("score", out var score) || score.ValueKind != JsonValueKind.Number
                || !score.TryGetInt32(out var n) || n is < 1 or > 5)
                return Invalid("nota ausente, não inteira ou fora de 1 a 5");
            if (!root.TryGetProperty("justification", out var just) || just.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(just.GetString()))
                return Invalid("justificativa ausente");

            var j = just.GetString()!.Trim();
            return new Verdict(n, j.Length > MaxJustificationLength ? j[..MaxJustificationLength] : j, ExecutionStatus.Ok);
        }
        catch (JsonException)
        {
            return Invalid("a resposta não é JSON");
        }
    }
}
