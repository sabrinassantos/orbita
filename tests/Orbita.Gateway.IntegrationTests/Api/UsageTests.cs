using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class UsageTests
{
    private static object Msg(int max = 10) => ApiHelpers.Message("orbita-economico", "Olá, mundo", max);

    private static decimal Num(ApiResult r, string part, string field) => r.Body.GetProperty(part).GetProperty(field).GetDecimal();

    [Fact]
    public async Task Usage_after_a_request_shows_spent_limits_and_period()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 200, quota: 100);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(), timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        var client = f.ClientWith(t.Token(f));
        await client.PostMessages(Msg());

        var r = await client.GetUsage();

        Assert.Equal(200, r.Status);
        Assert.Equal(4m, Num(r, "quota", "spent_usd"));
        Assert.Equal(4m, Num(r, "team_cap", "spent_usd"));
        Assert.Equal(100m, Num(r, "quota", "limit_usd"));
        Assert.Equal(200m, Num(r, "team_cap", "limit_usd"));
        Assert.Equal(4, (int)Num(r, "quota", "percent"));
        Assert.Equal(2, (int)Num(r, "team_cap", "percent"));
        Assert.Equal("2026-12-01T00:00:00Z", r.Body.GetProperty("period").GetProperty("start").GetString());
        Assert.Equal("2027-01-01T00:00:00Z", r.Body.GetProperty("period").GetProperty("end").GetString());
    }

    [Fact]
    public async Task A_teammate_spend_counts_only_in_the_team_cap()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 200, quota: 100, users: 2);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(), timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(1), 20, BudgetConfig.Now);
        await t.SeedSpentAsync(t.Sub(0), 5, BudgetConfig.Now);

        var r = await f.ClientWith(t.Token(f, 0)).GetUsage();

        Assert.Equal(5m, Num(r, "quota", "spent_usd"));
        Assert.Equal(25m, Num(r, "team_cap", "spent_usd"));
    }

    [Fact]
    public async Task In_flight_reservation_shows_as_reserved_not_spent()
    {
        await using var t = await TempTenant.CreateAsync(200, 100);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken());
        var client = f.ClientWith(t.Token(f));
        ApiResult? during = null;
        f.Simulated.OnCall = async () => during = await f.ClientWith(t.Token(f)).GetUsage();

        await client.PostMessages(Msg(10));

        Assert.Equal(10m, Num(during!, "quota", "reserved_usd"));
        Assert.Equal(0m, Num(during!, "quota", "spent_usd"));
        Assert.Equal(10, (int)Num(during!, "quota", "percent"));
    }

    [Fact]
    public async Task Percent_is_spent_plus_reserved_over_limit()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 1000, quota: 100);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(), timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), 20, BudgetConfig.Now);
        await t.SeedOpenAsync(t.Sub(), 5, BudgetConfig.Now, BudgetConfig.Now.AddMinutes(5));

        var r = await f.ClientWith(t.Token(f)).GetUsage();

        Assert.Equal(25, (int)Num(r, "quota", "percent"));
    }

    [Fact]
    public async Task A_new_month_resets_spent_and_percent_and_moves_the_period()
    {
        await using var t = await TempTenant.CreateAsync(1000, 100);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(), timeProvider: time);
        await t.SeedSpentAsync(t.Sub(), 50, time.GetUtcNow());
        var client = f.ClientWith(t.Token(f));
        var december = await client.GetUsage();

        time.SetUtcNow(new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero));
        var january = await client.GetUsage();

        Assert.Equal(50m, Num(december, "quota", "spent_usd"));
        Assert.Equal(0m, Num(january, "quota", "spent_usd"));
        Assert.Equal(0, (int)Num(january, "quota", "percent"));
        Assert.Equal("2027-01-01T00:00:00Z", january.Body.GetProperty("period").GetProperty("start").GetString());
    }

    [Fact]
    public async Task Usage_has_no_side_effects_and_ignores_the_throttle_limits()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        using var f = new GatewayFactory(extraConfig: new() { ["Orbita:Limits:RequestsPerWindow"] = "3", ["Orbita:Limits:MaxConcurrent"] = "1" });
        var client = f.ClientWith(t.Token(f));

        for (var i = 0; i < 10; i++) Assert.Equal(200, (await client.GetUsage()).Status);

        Assert.Equal(0, await t.CountAsync());
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task Without_a_token_the_answer_is_401()
    {
        using var f = new GatewayFactory();

        var r = await f.CreateClient().GetUsage();

        Assert.Equal(401, r.Status);
        Assert.Equal("unauthenticated", r.ErrorCode);
    }

    [Fact]
    public async Task The_token_is_accepted_in_x_api_key_too()
    {
        using var f = new GatewayFactory();

        var r = await f.ClientWith(apiKey: f.Issuer.Ana()).GetUsage();

        Assert.Equal(200, r.Status);
    }

    [Fact]
    public async Task Unknown_user_and_user_of_another_tenant_get_the_same_403()
    {
        using var f = new GatewayFactory();
        var unknown = await f.ClientWith(f.Issuer.Token(Guid.NewGuid().ToString(), "vertice")).GetUsage();
        var crossTenant = await f.ClientWith(f.Issuer.Token(TestIssuer.BrunoSub, "vertice")).GetUsage();

        Assert.Equal((403, "user_not_provisioned"), (unknown.Status, unknown.ErrorCode));
        Assert.Equal((403, "user_not_provisioned"), (crossTenant.Status, crossTenant.ErrorCode));
    }

    [Fact]
    public async Task Ana_and_Bruno_each_see_only_their_own_plan_and_team_limits_and_a_tenant_header_is_ignored()
    {
        using var f = new GatewayFactory();
        var ana = f.ClientWith(f.Issuer.Ana());
        ana.DefaultRequestHeaders.Add("x-tenant-id", "acme");
        var bruno = f.ClientWith(f.Issuer.Bruno());

        var a = await ana.GetUsage();
        var b = await bruno.GetUsage();

        Assert.Equal((5m, 50m), (Num(a, "quota", "limit_usd"), Num(a, "team_cap", "limit_usd")));
        Assert.Equal((20m, 30m), (Num(b, "quota", "limit_usd"), Num(b, "team_cap", "limit_usd")));
    }
}
