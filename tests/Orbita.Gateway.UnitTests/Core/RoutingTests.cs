using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.UnitTests.Core;

public class RoutingTests
{
    private static readonly RoutingOptions Options = new();

    private static ChatMessage[] Text(int chars) => [new(ChatRole.User, new string('a', chars))];

    // --- Estimador (tarefa 1.2) ---

    [Theory]
    [InlineData(3000, 1000)]
    [InlineData(3001, 1001)]
    [InlineData(0, 0)]
    public void Estimator_divides_characters_by_three_rounding_up(int chars, int expected) =>
        Assert.Equal(expected, TokenEstimator.Estimate(Text(chars), 3));

    [Fact]
    public void Estimator_divisor_is_configurable() =>
        Assert.Equal(1001, TokenEstimator.Estimate(Text(4001), 4));

    [Fact]
    public void Estimator_counts_the_system_message()
    {
        ChatMessage[] messages = [new(ChatRole.System, new string('s', 3000)), new(ChatRole.User, new string('u', 3000))];
        Assert.Equal(2000, TokenEstimator.Estimate(messages, 3));
    }

    [Fact]
    public void Estimator_rejects_divisor_below_one() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TokenEstimator.Estimate(Text(10), 0));

    // --- Regra (tarefa 2.2) ---

    [Fact]
    public void Exactly_the_threshold_stays_economic() =>
        Assert.Equal(("orbita-economico", "padrao"), RouteRule.ChooseAuto(false, 2000, Options));

    [Fact]
    public void One_token_above_the_threshold_goes_premium() =>
        Assert.Equal(("orbita-premium", "prompt_longo"), RouteRule.ChooseAuto(false, 2001, Options));

    [Fact]
    public void Tools_go_premium_even_with_a_short_prompt() =>
        Assert.Equal(("orbita-premium", "uso_de_tools"), RouteRule.ChooseAuto(true, 10, Options));

    [Fact]
    public void Tools_and_long_prompt_together_report_tool_use() =>
        Assert.Equal(("orbita-premium", "uso_de_tools"), RouteRule.ChooseAuto(true, 5000, Options));

    [Fact]
    public void Same_input_gives_the_same_decision() =>
        Assert.Equal(RouteRule.ChooseAuto(false, 2500, Options), RouteRule.ChooseAuto(false, 2500, Options));

    // --- Configuração (tarefa 1.1) ---

    private static readonly string[] Catalog = ["orbita-economico", "orbita-premium"];

    [Fact]
    public void Default_options_are_valid() => Assert.Empty(Options.Validate(Catalog));

    [Fact]
    public void Missing_target_alias_is_an_error() =>
        Assert.Contains(new RoutingOptions { PremiumAlias = "orbita-ultra" }.Validate(Catalog), e => e.Contains("PremiumAlias"));

    [Fact]
    public void Divisor_below_one_is_an_error() =>
        Assert.Contains(new RoutingOptions { CharsPerToken = 0 }.Validate(Catalog), e => e.Contains("CharsPerToken"));

    [Fact]
    public void Auto_alias_cannot_be_in_the_catalog() =>
        Assert.Contains(Options.Validate([.. Catalog, "orbita-auto"]), e => e.Contains("reservado"));

    // --- Pipeline: passos de Rota (tarefas 2.3 e 5.1, nível unitário) ---

    private static readonly InMemoryCatalogStore Store = new([
        new ModelDefinition("orbita-economico", "simulated", "eco", 1, 5, 1000, null, false),
        new ModelDefinition("orbita-premium", "simulated", "pro", 3, 15, 10000, null, false),
    ]);

    private static RequestContext Ctx(string model, int chars, bool tools, params string[] allowed)
    {
        var plan = new PlanInfo(Guid.NewGuid(), "p", 1m, allowed);
        var request = new MessageRequest { Model = model, Messages = Text(chars), HasTools = tools };
        return new RequestContext("req_1", new Caller("vertice", "s", null), request)
        {
            User = new UserInfo("s", "vertice", "Ana", new TeamInfo(Guid.NewGuid(), "t", 10m), plan),
        };
    }

    /// <summary>Os dois passos da Rota, na ordem do pipeline: primeiro a estimativa, depois a resolução do alias.</summary>
    private static async Task<CanonicalError?> Route(RequestContext ctx)
    {
        await new EstimateTokensStep(Options).ExecuteAsync(ctx, default);
        return await new RouteStep(Store, Options).ExecuteAsync(ctx, default);
    }

    [Fact]
    public void Resolver_is_pure_and_needs_no_request_context()
    {
        var allowed = new[] { "orbita-economico", "orbita-premium" };

        var auto = RouteResolver.Resolve("orbita-auto", hasTools: true, estimatedTokens: 10, allowed, Options, Store);
        Assert.Equal(new RouteDecision("orbita-premium", "uso_de_tools"), auto.Decision);
        Assert.Equal("orbita-auto", auto.RecognizedAlias);
        Assert.Null(auto.Error);

        var unknown = RouteResolver.Resolve("orbita-automatico", false, 10, allowed, Options, Store);
        Assert.Equal("unknown_model", unknown.Error!.Code);
        Assert.Null(unknown.RecognizedAlias); // o texto cru do cliente nunca é reconhecido

        var denied = RouteResolver.Resolve("orbita-premium", false, 10, ["orbita-economico"], Options, Store);
        Assert.Equal("alias_not_allowed", denied.Error!.Code);
        Assert.Null(denied.Decision); // a Rota nem chegou a ser definida
    }

    [Fact]
    public async Task Auto_with_premium_denied_falls_back_to_economic_with_warning()
    {
        var ctx = Ctx("orbita-auto", 10, true, "orbita-economico");

        var error = await Route(ctx);

        Assert.Null(error);
        Assert.Equal(new RouteDecision("orbita-economico", "premium_negado_por_plano", "premium_negado_por_plano"), ctx.Route);
        Assert.Equal("orbita-economico", ctx.Model!.Alias);
    }

    [Fact]
    public async Task Explicit_premium_outside_the_plan_is_403()
    {
        var error = await Route(Ctx("orbita-premium", 10, false, "orbita-economico"));
        Assert.Equal(("alias_not_allowed", 403), (error!.Code, error.Status));
    }

    [Fact]
    public async Task Near_miss_alias_is_unknown_model()
    {
        var error = await Route(Ctx("orbita-automatico", 10, false, "orbita-economico"));
        Assert.Equal("unknown_model", error!.Code);
    }

    [Fact]
    public async Task Input_size_is_checked_against_the_final_alias_inclusive_of_the_limit()
    {
        var atLimit = Ctx("orbita-economico", 3000, false, "orbita-economico"); // 1000 tokens = limite
        var over = Ctx("orbita-economico", 3001, false, "orbita-economico");
        await Route(atLimit);
        await Route(over);

        Assert.Null(await new InputSizeStep().ExecuteAsync(atLimit, default));
        var error = await new InputSizeStep().ExecuteAsync(over, default);
        Assert.Equal(("context_too_large", 400), (error!.Code, error.Status));
    }
}
