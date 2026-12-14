using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class RoutingTests
{
    private static Dictionary<string, string?> SmallEconomic(int max) => new() { ["Orbita:Models:0:MaxInputTokens"] = max.ToString() };

    [Fact]
    public async Task Auto_short_request_goes_to_economic_even_for_a_premium_plan()
    {
        using var f = new GatewayFactory();
        var r = await f.ClientWith(f.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-auto"));

        Assert.Equal(200, r.Status);
        Assert.Equal("orbita-economico", r.RouteAlias());
        Assert.Equal("padrao", r.RouteReason());
        Assert.Equal("simulated-economico", f.Simulated.LastModelId);
        Assert.Null(r.Header("x-orbita-route-warning"));
    }

    [Fact]
    public async Task Auto_long_prompt_goes_to_premium()
    {
        using var f = new GatewayFactory();
        var r = await f.ClientWith(f.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-auto", chars: 6001));

        Assert.Equal(200, r.Status);
        Assert.Equal("orbita-premium", r.RouteAlias());
        Assert.Equal("prompt_longo", r.RouteReason());
        Assert.Equal("simulated-premium", f.Simulated.LastModelId);
    }

    [Fact]
    public async Task Auto_exactly_at_the_threshold_stays_economic()
    {
        using var f = new GatewayFactory();
        var r = await f.ClientWith(f.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-auto", chars: 6000));

        Assert.Equal("orbita-economico", r.RouteAlias());
        Assert.Equal("padrao", r.RouteReason());
    }

    [Fact]
    public async Task Auto_with_tools_goes_to_premium_and_tools_win_over_long_prompt()
    {
        using var f = new GatewayFactory();
        var client = f.ClientWith(f.Issuer.Bruno());

        var shortWithTools = await client.PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));
        var longWithTools = await client.PostMessages(RoutingHelpers.Request("orbita-auto", chars: 9000, tools: true));

        Assert.Equal(("orbita-premium", "uso_de_tools"), (shortWithTools.RouteAlias(), shortWithTools.RouteReason()));
        Assert.Equal(("orbita-premium", "uso_de_tools"), (longWithTools.RouteAlias(), longWithTools.RouteReason()));
    }

    [Fact]
    public async Task Explicit_alias_is_respected_with_its_own_reason()
    {
        using var f = new GatewayFactory();
        var r = await f.ClientWith(f.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-premium"));

        Assert.Equal(200, r.Status);
        Assert.Equal(("orbita-premium", "alias_explicito"), (r.RouteAlias(), r.RouteReason()));
        Assert.Equal("simulated-premium", f.Simulated.LastModelId);
    }

    [Fact]
    public async Task Near_miss_alias_is_unknown_model_without_route_headers()
    {
        using var f = new GatewayFactory();
        var r = await f.ClientWith(f.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-automatico"));

        Assert.Equal(400, r.Status);
        Assert.Equal("unknown_model", r.ErrorCode);
        Assert.Null(r.RouteAlias());
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task Errors_before_the_route_carry_no_route_headers()
    {
        using var f = new GatewayFactory();
        var client = f.ClientWith(f.Issuer.Ana());

        var streaming = await client.PostMessages(ApiHelpers.Message("orbita-auto", stream: true));
        var invalid = await client.PostMessages(new { model = "orbita-auto", messages = new[] { new { role = "user", content = "oi" } } });

        Assert.Equal("streaming_not_supported", streaming.ErrorCode);
        Assert.Equal("invalid_request", invalid.ErrorCode);
        Assert.Null(streaming.RouteAlias());
        Assert.Null(invalid.RouteAlias());
    }

    // --- Premium negado pelo Plano ---

    [Fact]
    public async Task Basic_plan_with_auto_and_tools_falls_back_to_economic_with_warning()
    {
        using var f = new GatewayFactory();
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));

        Assert.Equal(200, r.Status);
        Assert.Equal(("orbita-economico", "premium_negado_por_plano"), (r.RouteAlias(), r.RouteReason()));
        Assert.Equal("premium_negado_por_plano", r.Header("x-orbita-route-warning"));
        Assert.Equal("simulated-economico", f.Simulated.LastModelId);
    }

    [Fact]
    public async Task Basic_plan_with_explicit_premium_is_still_403()
    {
        using var f = new GatewayFactory();
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(RoutingHelpers.Request("orbita-premium"));

        Assert.Equal(403, r.Status);
        Assert.Equal("alias_not_allowed", r.ErrorCode);
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task Plan_change_in_the_database_changes_the_route_without_a_new_token()
    {
        var tenant = "tmp-" + Guid.NewGuid().ToString("N")[..8];
        var sub = Guid.NewGuid().ToString();
        var basic = Guid.NewGuid();
        var premium = Guid.NewGuid();
        var team = Guid.NewGuid();
        await AuthTests.Owner(tenant, $@"
            INSERT INTO tenants (id, name) VALUES ('{tenant}', 'Temp');
            INSERT INTO plans (tenant_id, id, code, name, monthly_quota_usd, allowed_aliases) VALUES
              ('{tenant}', '{basic}', 'basico', 'Básico', 1, ARRAY['orbita-economico']),
              ('{tenant}', '{premium}', 'premium', 'Premium', 5, ARRAY['orbita-economico','orbita-premium']);
            INSERT INTO teams (tenant_id, id, name, monthly_cap_usd) VALUES ('{tenant}', '{team}', 'T', 10);
            INSERT INTO users (sub, tenant_id, team_id, plan_id, display_name) VALUES ('{sub}', '{tenant}', '{team}', '{basic}', 'Temp');");
        try
        {
            using var f = new GatewayFactory();
            var client = f.ClientWith(f.Issuer.Token(sub, tenant)); // um único token

            var before = await client.PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));
            await AuthTests.Owner(tenant, $"UPDATE users SET plan_id = '{premium}' WHERE sub = '{sub}'");
            var after = await client.PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));

            Assert.Equal("premium_negado_por_plano", before.RouteReason());
            Assert.Equal(("orbita-premium", "uso_de_tools"), (after.RouteAlias(), after.RouteReason()));
        }
        finally
        {
            await AuthTests.Owner(tenant, $"DELETE FROM budget_reservations WHERE tenant_id = '{tenant}'; DELETE FROM users WHERE tenant_id = '{tenant}'; DELETE FROM teams WHERE tenant_id = '{tenant}'; DELETE FROM plans WHERE tenant_id = '{tenant}'");
            // O Tenant fica: a trilha de auditoria é imutável (nem o dono apaga) e referencia o tenant.
        }
    }

    // --- context_too_large ---

    [Fact]
    public async Task Explicit_alias_above_max_input_is_400_without_calling_the_provider()
    {
        using var f = new GatewayFactory(extraConfig: SmallEconomic(1000));
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(RoutingHelpers.Request("orbita-economico", chars: 3001));

        Assert.Equal(400, r.Status);
        Assert.Equal("context_too_large", r.ErrorCode);
        Assert.Equal(0, f.Simulated.Calls);
        Assert.Null(r.RouteAlias());
    }

    [Fact]
    public async Task Exactly_at_max_input_goes_through()
    {
        using var f = new GatewayFactory(extraConfig: SmallEconomic(1000));
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(RoutingHelpers.Request("orbita-economico", chars: 3000));

        Assert.Equal(200, r.Status);
        Assert.Equal(1, f.Simulated.Calls);
    }

    [Fact]
    public async Task Auto_uses_the_limit_of_the_final_alias_after_the_plan_fallback()
    {
        // Ana (básico) pede auto com tools: a Rota cai no econômico (limite 2.000) e o prompt de 9.000 caracteres (3.000 tokens) o ultrapassa, mesmo cabendo no premium (10.000).
        using var f = new GatewayFactory(extraConfig: new() { ["Orbita:Models:0:MaxInputTokens"] = "2000", ["Orbita:Models:1:MaxInputTokens"] = "10000" });
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(RoutingHelpers.Request("orbita-auto", chars: 9000, tools: true));

        Assert.Equal("context_too_large", r.ErrorCode);
        Assert.Equal(0, f.Simulated.Calls);
    }

    // --- Log, isolamento, estado, catálogos ---

    [Fact]
    public async Task Log_has_route_metadata_but_never_the_prompt_text()
    {
        using var f = new GatewayFactory();
        await f.ClientWith(f.Issuer.Bruno()).PostMessages(ApiHelpers.Message("orbita-auto", text: "SEGREDO-DA-ATA-XYZ"));

        var line = Assert.Single(f.Logs.Lines, l => l.Contains("route_alias="));
        Assert.Contains("route_alias=orbita-economico", line);
        Assert.Contains("route_reason=padrao", line);
        Assert.DoesNotContain(f.Logs.Lines, l => l.Contains("SEGREDO-DA-ATA-XYZ"));
    }

    [Fact]
    public async Task Same_request_gives_each_tenant_its_own_route_without_leaking_the_other_plan()
    {
        using var f = new GatewayFactory();
        var ana = await f.ClientWith(f.Issuer.Ana()).PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));
        var bruno = await f.ClientWith(f.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));

        Assert.Equal("premium_negado_por_plano", ana.RouteReason());
        Assert.Equal("uso_de_tools", bruno.RouteReason());
        Assert.DoesNotContain("orbita-premium", ana.Raw);
        Assert.DoesNotContain("acme", ana.Raw);
    }

    [Fact]
    public async Task Two_gateway_instances_on_the_same_database_route_the_same_way()
    {
        using var a = new GatewayFactory();
        using var b = new GatewayFactory();
        var ra = await a.ClientWith(a.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-auto", chars: 7000));
        var rb = await b.ClientWith(b.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-auto", chars: 7000));

        Assert.Equal((ra.RouteAlias(), ra.RouteReason()), (rb.RouteAlias(), rb.RouteReason()));
        Assert.Equal("prompt_longo", ra.RouteReason());
    }

    [Theory]
    [InlineData(CatalogKind.SimulatedAsAnthropic)]
    [InlineData(CatalogKind.SimulatedAsOpenAi)]
    public async Task Same_routes_with_either_simulated_catalog(CatalogKind kind)
    {
        using var f = new GatewayFactory(catalog: kind);
        var bruno = f.ClientWith(f.Issuer.Bruno());
        var ana = f.ClientWith(f.Issuer.Ana());

        var longPrompt = await bruno.PostMessages(RoutingHelpers.Request("orbita-auto", chars: 6001));
        var denied = await ana.PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));
        var tooBig = await ana.PostMessages(RoutingHelpers.Request("orbita-economico", chars: 700_000));

        Assert.Equal(("orbita-premium", "prompt_longo"), (longPrompt.RouteAlias(), longPrompt.RouteReason()));
        Assert.Equal("premium_negado_por_plano", denied.RouteReason());
        Assert.Equal("context_too_large", tooBig.ErrorCode);
    }

    // --- Inicialização ---

    [Fact]
    public void Routing_pointing_to_a_missing_alias_prevents_startup()
    {
        using var f = new GatewayFactory(extraConfig: new() { ["Orbita:Routing:PremiumAlias"] = "orbita-ultra" });
        var ex = Assert.ThrowsAny<Exception>(() => f.CreateClient());
        Assert.Contains("Rota inválida", ex.ToString());
    }
}
