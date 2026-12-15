using Orbita.Evals;

namespace Orbita.Gateway.UnitTests.Evals;

public class CaseTests
{
    private readonly List<(string File, string Json)> _files = [];

    private void Write(string name, string json)
    {
        _files.RemoveAll(f => f.File == name + ".json");
        _files.Add((name + ".json", json));
    }

    private IReadOnlyList<EvalCase> LoadAll() => CaseLoader.Parse(_files);

    private static string Json(string id = "c1", string alias = "orbita-economico", string rubric = "[\"critério\"]", int maxTokens = 100, string prompt = "oi") =>
        $$"""{"id":"{{id}}","front":"Office","alias":"{{alias}}","prompt":"{{prompt}}","rubric":{{rubric}},"max_tokens":{{maxTokens}}}""";

    [Fact]
    public void A_valid_case_loads()
    {
        Write("a", Json());
        var c = Assert.Single(LoadAll());
        Assert.Equal(("c1", "orbita-economico", 100), (c.Id, c.Alias, c.MaxTokens));
    }

    [Fact]
    public void A_repeated_id_is_refused_naming_the_case()
    {
        Write("a", Json("igual"));
        Write("b", Json("igual"));
        Assert.Contains("igual", Assert.Throws<EvalConfigException>(() => LoadAll()).Message);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"\"]")]
    public void An_empty_rubric_is_refused_naming_the_case(string rubric)
    {
        Write("a", Json("sem-rubrica", rubric: rubric));
        Assert.Contains("sem-rubrica", Assert.Throws<EvalConfigException>(() => LoadAll()).Message);
    }

    [Fact]
    public void An_unknown_alias_is_refused_naming_the_case()
    {
        Write("a", Json("alias-ruim", alias: "gpt-x"));
        Assert.Contains("alias-ruim", Assert.Throws<EvalConfigException>(() => LoadAll()).Message);
    }

    [Fact]
    public void A_non_positive_max_tokens_is_refused() 
    {
        Write("a", Json("tokens", maxTokens: 0));
        Assert.Contains("tokens", Assert.Throws<EvalConfigException>(() => LoadAll()).Message);
    }

    [Fact]
    public void Malformed_json_is_a_config_error()
    {
        Write("a", "{ não é json");
        Assert.Throws<EvalConfigException>(() => LoadAll());
    }

    [Fact]
    public void An_empty_must_contain_value_or_a_bad_pattern_is_refused()
    {
        Write("a", """{"id":"x1","alias":"orbita-economico","prompt":"p","rubric":["r"],"max_tokens":10,"must_contain":[""]}""");
        Assert.Contains("x1", Assert.Throws<EvalConfigException>(() => LoadAll()).Message);

        _files.Clear();
        Write("b", """{"id":"x2","alias":"orbita-economico","prompt":"p","rubric":["r"],"max_tokens":10,"must_not_match":["[abc"]}""");
        Assert.Contains("x2", Assert.Throws<EvalConfigException>(() => LoadAll()).Message);
    }
}

public class ProviderGuardTests
{
    private static Func<string, string?> Env(string? economico, string? premium) => name => name switch
    {
        "ORBITA_ECONOMICO_PROVIDER" => economico,
        "ORBITA_PREMIUM_PROVIDER" => premium,
        _ => null,
    };

    [Fact]
    public void Real_providers_on_both_aliases_pass() =>
        Assert.Null(ProviderGuard.Check(Env("anthropic", "Anthropic"), allowSimulated: false));

    [Theory]
    [InlineData("simulated", "anthropic", "orbita-economico")]
    [InlineData("anthropic", "simulated", "orbita-premium")]
    [InlineData(null, "anthropic", "orbita-economico")]
    [InlineData("anthropic", "", "orbita-premium")]
    public void Anything_else_is_refused_naming_the_alias(string? economico, string? premium, string alias)
    {
        var message = ProviderGuard.Check(Env(economico, premium), allowSimulated: false);
        Assert.NotNull(message);
        Assert.Contains(alias, message);
    }

    [Theory]
    [InlineData("simulated", "simulated", true)]
    [InlineData(null, "", true)]
    [InlineData("simulated", "anthropic", false)]
    [InlineData("anthropic", "anthropic", false)]
    public void Simulated_setup_only_when_both_aliases_are_simulated(string? economico, string? premium, bool expected) =>
        Assert.Equal(expected, ProviderGuard.IsSimulatedSetup(Env(economico, premium)));

    [Fact]
    public void The_explicit_test_flag_allows_the_simulated() =>
        Assert.Null(ProviderGuard.Check(Env("simulated", "simulated"), allowSimulated: true));
}
