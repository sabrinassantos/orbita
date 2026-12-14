using Orbita.Evals;

namespace Orbita.Gateway.UnitTests.Evals;

public class JudgeAndGateTests
{
    [Theory]
    [InlineData("orbita-economico", "orbita-premium")]
    [InlineData("orbita-premium", "orbita-economico")]
    public void The_judge_alias_is_the_other_one(string evaluated, string judge) =>
        Assert.Equal(judge, Judge.AliasFor(evaluated));

    [Fact]
    public void A_valid_verdict_keeps_score_and_justification()
    {
        var v = Judge.Parse("""{"score":4,"justification":"quase tudo"}""");
        Assert.Equal((4, "quase tudo", ExecutionStatus.Ok), (v.Score, v.Justification, v.Status));
    }

    [Fact]
    public void A_verdict_inside_a_code_fence_is_accepted()
    {
        var v = Judge.Parse("```json\n{\"score\":3,\"justification\":\"parcial\"}\n```");
        Assert.Equal((3, ExecutionStatus.Ok), (v.Score, v.Status));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a nota é 4")]
    [InlineData("""{"score":0,"justification":"x"}""")]
    [InlineData("""{"score":6,"justification":"x"}""")]
    [InlineData("""{"score":3.5,"justification":"x"}""")]
    [InlineData("""{"score":"4","justification":"x"}""")]
    [InlineData("""{"score":4}""")]
    [InlineData("""{"score":4,"justification":"  "}""")]
    [InlineData("[1,2]")]
    public void An_invalid_verdict_is_score_one_and_flagged(string? text)
    {
        var v = Judge.Parse(text);
        Assert.Equal((1, ExecutionStatus.InvalidVerdict), (v.Score, v.Status));
    }

    [Fact]
    public void A_long_justification_is_cut_to_500_characters()
    {
        var v = Judge.Parse($"{{\"score\":5,\"justification\":\"{new string('a', 800)}\"}}");
        Assert.Equal(500, v.Justification.Length);
    }

    [Fact]
    public void The_judge_prompt_carries_the_task_the_rubric_and_the_answer()
    {
        var prompt = Judge.BuildPrompt(FakeGateway.Case(prompt: "PERGUNTA"), "RESPOSTA");
        Assert.Contains("PERGUNTA", prompt);
        Assert.Contains("- critério objetivo", prompt);
        Assert.Contains("RESPOSTA", prompt);
    }

    private static CaseScores Scores(string id, params int[] s) => new(id, s);

    [Fact]
    public void An_approved_round()
    {
        // 6 casos x 3: 17 de 18 com nota >= 3, média 4,33, nenhum caso reprova o piso.
        var cases = new[]
        {
            Scores("a", 5, 5, 5), Scores("b", 5, 5, 5), Scores("c", 5, 5, 5),
            Scores("d", 5, 4, 4), Scores("e", 5, 4, 4), Scores("f", 5, 5, 2),
        };
        var g = EvalGate.Evaluate(cases);
        Assert.True(g.Passed, string.Join("; ", g.Reasons));
        Assert.Empty(g.FailedFloorCases);
    }

    [Fact]
    public void A_mean_below_four_fails()
    {
        var g = EvalGate.Evaluate([Scores("a", 4, 4, 4), Scores("b", 3, 4, 4), Scores("c", 3, 3, 4), Scores("d", 3, 3, 4), Scores("e", 4, 3, 3), Scores("f", 4, 4, 3)]);
        Assert.False(g.Passed);
        Assert.Contains(g.Reasons, r => r.StartsWith("média global"));
    }

    [Fact]
    public void Too_many_low_scores_fails_the_percentage_even_with_a_high_mean()
    {
        // 15 de 18 com nota >= 3 (83%), média 4,3.
        var g = EvalGate.Evaluate([Scores("a", 5, 5, 5), Scores("b", 5, 5, 5), Scores("c", 5, 5, 5), Scores("d", 5, 5, 5), Scores("e", 5, 5, 2), Scores("f", 5, 5, 2)]);
        Assert.False(g.Passed);
        Assert.Contains(g.Reasons, r => r.Contains('%'));
    }

    [Fact]
    public void An_isolated_low_score_passes()
    {
        var g = EvalGate.Evaluate([Scores("a", 5, 5, 5), Scores("b", 5, 5, 5), Scores("c", 5, 5, 5), Scores("d", 5, 5, 5), Scores("e", 5, 5, 5), Scores("f", 5, 5, 2)]);
        Assert.True(g.Passed);
    }

    [Fact]
    public void A_weak_case_hidden_by_the_mean_fails_the_floor()
    {
        // O caso "f" (3, 3, 2) tem média 2,67 e só uma nota abaixo de 3: 17 de 18 passam e a média global é alta.
        var g = EvalGate.Evaluate([Scores("a", 5, 5, 5), Scores("b", 5, 5, 5), Scores("c", 5, 5, 5), Scores("d", 5, 5, 5), Scores("e", 5, 5, 5), Scores("f", 3, 3, 2)]);
        Assert.Equal(["f"], g.FailedFloorCases);
        Assert.False(g.Passed);
        Assert.Contains("piso do caso f", g.Reasons);
    }

    [Theory]
    [InlineData(new[] { 4, 2, 2 }, true)]   // média 2,67 e 2 de 3 abaixo de 3
    [InlineData(new[] { 5, 2, 2 }, true)]   // média 3,0, mas mais da metade abaixo de 3
    [InlineData(new[] { 5, 5, 2 }, false)]
    [InlineData(new[] { 3, 3, 3 }, false)]  // média exatamente 3,0: passa
    [InlineData(new[] { 5, 5, 2, 2 }, false)] // exatamente metade abaixo: não é "mais da metade"
    [InlineData(new[] { 5, 2, 2, 2 }, true)]
    public void The_floor_boundaries(int[] scores, bool failsFloor) =>
        Assert.Equal(failsFloor, new CaseScores("x", scores).FailsFloor);

    [Fact]
    public void The_exact_limits_pass()
    {
        // Média exatamente 4,0 e 90,0% exatos (9 de 10 com nota >= 3 em 10 execuções), sem caso reprovando o piso.
        var g = EvalGate.Evaluate([Scores("a", 5, 5, 5, 5, 5), Scores("b", 5, 5, 5, 5, 5), Scores("c", 4, 4, 4, 4, 4), Scores("d", 3, 3, 3, 3, 3), Scores("e", 4, 4, 4, 4, 4)]);
        Assert.Equal(4.2m, g.Mean);
        var exact = EvalGate.Evaluate([Scores("a", 5, 5, 5, 5, 5, 5, 5, 5, 5, 5), Scores("b", 3, 3, 3, 3, 3, 3, 3, 3, 3, 3), Scores("c", 4, 4, 4, 4, 4, 4, 4, 4, 4, 4)]);
        Assert.Equal(4m, exact.Mean);
        Assert.Equal(100m, exact.PercentAtLeastPass);
        Assert.True(exact.Passed);
    }

    [Fact]
    public void Exactly_ninety_percent_passes_and_just_below_fails()
    {
        // 10 execuções em um caso com 9 notas altas e 1 baixa: 90,0% exatos.
        var ninety = EvalGate.Evaluate([Scores("a", 5, 5, 5, 5, 5, 5, 5, 5, 5, 2)]);
        Assert.Equal(90m, ninety.PercentAtLeastPass);
        Assert.True(ninety.Passed);

        var below = EvalGate.Evaluate([Scores("a", 5, 5, 5, 5, 5, 5, 5, 5, 2, 2)]);
        Assert.Equal(80m, below.PercentAtLeastPass);
        Assert.False(below.Passed);
    }

    [Fact]
    public void No_executions_is_not_an_approval() => Assert.False(EvalGate.Evaluate([]).Passed);
}
