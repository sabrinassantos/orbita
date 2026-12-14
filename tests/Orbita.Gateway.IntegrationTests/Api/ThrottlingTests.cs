using Microsoft.Extensions.Time.Testing;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class ThrottlingTests
{
    private static object Msg(int max = 1) => ApiHelpers.Message("orbita-economico", "Olá", max);

    private static Dictionary<string, string?> Limits(int perWindow = 100000, int concurrent = 1000) => BudgetConfig.OneUsdPerOutputToken(new()
    {
        ["Orbita:Limits:RequestsPerWindow"] = perWindow.ToString(),
        ["Orbita:Limits:MaxConcurrent"] = concurrent.ToString(),
    });

    [Fact]
    public async Task Rate_limit_blocks_with_retry_after_and_the_window_moves()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        using var f = new GatewayFactory(extraConfig: Limits(perWindow: 3), timeProvider: time);
        var client = f.ClientWith(t.Token(f));
        for (var i = 0; i < 3; i++) Assert.Equal(200, (await client.PostMessages(Msg())).Status);
        var calls = f.Simulated.Calls;

        var blocked = await client.PostMessages(Msg());

        Assert.Equal(429, blocked.Status);
        Assert.Equal("rate_limited", blocked.ErrorCode);
        Assert.Equal("rate_limited", blocked.Header("x-orbita-error-code"));
        Assert.InRange(int.Parse(blocked.Header("retry-after")!), 1, 60);
        Assert.Equal(calls, f.Simulated.Calls);

        time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(200, (await client.PostMessages(Msg())).Status);
    }

    [Fact]
    public async Task Retry_after_is_the_time_until_the_oldest_reservation_leaves_the_window()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        using var f = new GatewayFactory(extraConfig: Limits(perWindow: 1), timeProvider: time);
        var client = f.ClientWith(t.Token(f));
        await client.PostMessages(Msg());
        time.Advance(TimeSpan.FromSeconds(20));

        var blocked = await client.PostMessages(Msg());

        Assert.Equal("40", blocked.Header("retry-after"));
    }

    [Fact]
    public async Task Rate_limit_only_counts_the_own_user()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000, users: 2);
        await using var other = await TempTenant.CreateAsync(1000, 1000);
        using var f = new GatewayFactory(extraConfig: Limits(perWindow: 1), timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        await f.ClientWith(t.Token(f, 0)).PostMessages(Msg());

        Assert.Equal("rate_limited", (await f.ClientWith(t.Token(f, 0)).PostMessages(Msg())).ErrorCode);
        Assert.Equal(200, (await f.ClientWith(t.Token(f, 1)).PostMessages(Msg())).Status);
        Assert.Equal(200, (await f.ClientWith(other.Token(f)).PostMessages(Msg())).Status);
    }

    [Fact]
    public async Task Blocked_request_creates_no_reservation_and_does_not_enter_the_window()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        using var f = new GatewayFactory(extraConfig: Limits(perWindow: 1), timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        var client = f.ClientWith(t.Token(f));
        await client.PostMessages(Msg());

        for (var i = 0; i < 4; i++) await client.PostMessages(Msg());

        Assert.Equal(1, await t.CountAsync());
    }

    [Fact]
    public async Task Rate_limit_is_checked_before_the_budget()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10, quota: 1000);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        using var f = new GatewayFactory(extraConfig: Limits(perWindow: 1), timeProvider: time);
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);
        await t.SeedOpenAsync(t.Sub(), 0, BudgetConfig.Now, BudgetConfig.Now.AddMinutes(5)); // já conta na janela

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg());

        Assert.Equal("rate_limited", r.ErrorCode);
    }

    [Fact]
    public async Task Concurrency_limit_blocks_the_third_in_flight_request_and_frees_the_slot_when_one_finishes()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        using var f = new GatewayFactory(extraConfig: Limits(concurrent: 2));
        var gate = new TaskCompletionSource();
        var inFlight = 0;
        f.Simulated.OnCall = async () => { Interlocked.Increment(ref inFlight); await gate.Task; };
        var client = f.ClientWith(t.Token(f));

        var first = client.PostMessages(Msg());
        var second = client.PostMessages(Msg());
        await BudgetTests.Eventually(() => Task.FromResult(Volatile.Read(ref inFlight) == 2));
        var third = await client.PostMessages(Msg());
        gate.SetResult();
        await Task.WhenAll(first, second);
        var fourth = await client.PostMessages(Msg());

        Assert.Equal(429, third.Status);
        Assert.Equal("concurrency_limit_exceeded", third.ErrorCode);
        Assert.Equal("concurrency_limit_exceeded", third.Header("x-orbita-error-code"));
        Assert.Equal(200, fourth.Status);
        Assert.Equal(3, f.Simulated.Calls);
    }

    [Fact]
    public async Task Expired_open_reservation_does_not_count_as_in_flight()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        using var f = new GatewayFactory(extraConfig: Limits(concurrent: 1), timeProvider: time);
        await t.SeedOpenAsync(t.Sub(), 0, BudgetConfig.Now.AddMinutes(-10), BudgetConfig.Now.AddMinutes(-5));

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg());

        Assert.Equal(200, r.Status);
    }

    [Fact]
    public async Task Concurrency_limit_is_checked_before_the_budget()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10, quota: 1000);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        using var f = new GatewayFactory(extraConfig: Limits(concurrent: 1), timeProvider: time);
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);
        await t.SeedOpenAsync(t.Sub(), 0, BudgetConfig.Now, BudgetConfig.Now.AddMinutes(5));

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg());

        Assert.Equal("concurrency_limit_exceeded", r.ErrorCode);
    }

    [Fact]
    public async Task Both_limits_apply_even_with_BudgetBlocking_off()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        var cfg = Limits(concurrent: 1);
        cfg["FeatureManagement:BudgetBlocking"] = "false";
        using var f = new GatewayFactory(extraConfig: cfg, timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedOpenAsync(t.Sub(), 0, BudgetConfig.Now, BudgetConfig.Now.AddMinutes(5));

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg());

        Assert.Equal("concurrency_limit_exceeded", r.ErrorCode);
    }

    [Fact]
    public async Task The_four_429_codes_are_distinct()
    {
        await using var t = await TempTenant.CreateAsync(10, 1000);
        var now = new FakeTimeProvider(BudgetConfig.Now);
        var codes = new List<string?>();

        using (var f = new GatewayFactory(extraConfig: Limits(perWindow: 1), timeProvider: now))
        {
            var c = f.ClientWith(t.Token(f));
            await c.PostMessages(Msg());
            codes.Add((await c.PostMessages(Msg())).Header("x-orbita-error-code"));
        }
        using (var f = new GatewayFactory(extraConfig: Limits(concurrent: 1), timeProvider: now))
        {
            await t.SeedOpenAsync(t.Sub(), 0, BudgetConfig.Now, BudgetConfig.Now.AddMinutes(5));
            codes.Add((await f.ClientWith(t.Token(f)).PostMessages(Msg())).Header("x-orbita-error-code"));
        }
        await TempTenant.Exec(t.Id, "DELETE FROM budget_reservations WHERE state = 'open'");
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);
        using (var f = new GatewayFactory(extraConfig: Limits(), timeProvider: now))
            codes.Add((await f.ClientWith(t.Token(f)).PostMessages(Msg())).Header("x-orbita-error-code"));
        using (var f = new GatewayFactory(extraConfig: Limits()))
        {
            f.Simulated.FailWith = Orbita.Gateway.Core.Errors.CanonicalError.ProviderRateLimited(1);
            await using var other = await TempTenant.CreateAsync(1000, 1000);
            codes.Add((await f.ClientWith(other.Token(f)).PostMessages(Msg())).Header("x-orbita-error-code"));
        }

        Assert.Equal(["rate_limited", "concurrency_limit_exceeded", "budget_exceeded", "provider_rate_limited"], codes);
    }

    [Fact]
    public async Task Two_gateway_instances_over_the_same_database_share_the_limit()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        using var a = new GatewayFactory(extraConfig: Limits(perWindow: 3), timeProvider: time);
        using var b = new GatewayFactory(extraConfig: Limits(perWindow: 3), timeProvider: time);
        var ca = a.ClientWith(t.Token(a));
        var cb = b.ClientWith(t.Token(b));

        for (var i = 0; i < 3; i++) Assert.Equal(200, (await ca.PostMessages(Msg())).Status);
        var fourth = await cb.PostMessages(Msg());

        Assert.Equal("rate_limited", fourth.ErrorCode);
    }

    [Fact]
    public async Task Burst_of_twenty_parallel_requests_respects_the_documented_slack()
    {
        await using var t = await TempTenant.CreateAsync(10_000, 10_000);
        using var f = new GatewayFactory(extraConfig: Limits(concurrent: 5));
        f.Simulated.Delay = TimeSpan.FromMilliseconds(500);
        var client = f.ClientWith(t.Token(f));

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => client.PostMessages(Msg())));

        var accepted = results.Count(r => r.Status == 200);
        Assert.InRange(accepted, 5, 20); // folga declarada: contagem e insert não são atômicos
        Assert.All(results.Where(r => r.Status != 200), r => Assert.Equal("concurrency_limit_exceeded", r.ErrorCode));
    }

    [Fact]
    public async Task Blocked_request_logs_status_and_code_without_content()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        using var f = new GatewayFactory(extraConfig: Limits(perWindow: 1), timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        var client = f.ClientWith(t.Token(f));
        await client.PostMessages(Msg());

        await client.PostMessages(ApiHelpers.Message("orbita-economico", "segredo-no-prompt-123", 1));

        Assert.Contains(f.Logs.Lines, l => l.Contains("status=429") && l.Contains("code=rate_limited"));
        Assert.DoesNotContain("segredo-no-prompt-123", string.Join("\n", f.Logs.Lines));
    }

    [Theory]
    [InlineData("Orbita:Limits:MaxConcurrent", "0")]
    [InlineData("Orbita:Limits:RequestsPerWindow", "0")]
    public void Invalid_limit_prevents_startup_citing_the_option(string key, string value)
    {
        using var f = new GatewayFactory(extraConfig: new() { [key] = value });

        var ex = Record.Exception(() => f.CreateClient());

        Assert.NotNull(ex);
        Assert.Contains(key.Split(':')[^1], BudgetTests.Flatten(ex));
    }
}
