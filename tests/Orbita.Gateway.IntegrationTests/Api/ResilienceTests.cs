using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class ResilienceTests
{
    private static object Msg() => ApiHelpers.Message("orbita-economico", "Olá", 10);

    private static GatewayFactory Factory(Dictionary<string, string?>? more = null)
    {
        var config = new Dictionary<string, string?>
        {
            ["Orbita:Resilience:BackoffBase"] = "00:00:00.010",
            ["Orbita:Resilience:RetryAfterCap"] = "00:00:00.050",
            ["Orbita:Resilience:ProviderTimeout"] = "00:00:30",
        };
        if (more is not null) foreach (var (k, v) in more) config[k] = v;
        return new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(config));
    }

    private static CanonicalErrorException Transient() => new(CanonicalError.ProviderError(retryable: true));

    private static async Task AssertBalanceUntouched(HttpClient client, TempTenant t, string finalState)
    {
        var usage = await client.GetUsage();
        Assert.Equal(0m, usage.Body.GetProperty("quota").GetProperty("spent_usd").GetDecimal());
        Assert.Equal(0m, usage.Body.GetProperty("quota").GetProperty("reserved_usd").GetDecimal());
        Assert.Equal(0m, usage.Body.GetProperty("team_cap").GetProperty("reserved_usd").GetDecimal());
        Assert.Equal(1, await t.CountAsync($"state = '{finalState}'"));
    }

    [Fact]
    public async Task Provider_timeout_returns_504_does_not_retry_and_releases_the_reservation()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory(new() { ["Orbita:Resilience:ProviderTimeout"] = "00:00:00.200" });
        f.Simulated.Delay = TimeSpan.FromSeconds(5);
        var client = f.ClientWith(t.Token(f));

        var r = await client.PostMessages(Msg());

        Assert.Equal(504, r.Status);
        Assert.Equal("provider_timeout", r.ErrorCode);
        Assert.Equal(1, f.Simulated.Calls);
        await AssertBalanceUntouched(client, t, "released");
    }

    [Fact]
    public async Task Transient_failure_then_success_returns_200_with_one_reservation_settled_by_the_response()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        f.Simulated.Enqueue(Transient());
        f.Simulated.Enqueue(null);

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg());

        Assert.Equal(200, r.Status);
        Assert.Equal(2, f.Simulated.Calls);
        Assert.Equal(1, await t.CountAsync());
        Assert.Equal(3m, await t.ScalarAsync<decimal>($"SELECT settled_usd FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
    }

    [Fact]
    public async Task Persistent_5xx_returns_502_after_the_single_retry_and_releases()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        f.Simulated.Enqueue(Transient());
        f.Simulated.Enqueue(Transient());
        var client = f.ClientWith(t.Token(f));

        var r = await client.PostMessages(Msg());

        Assert.Equal(502, r.Status);
        Assert.Equal("provider_error", r.ErrorCode);
        Assert.Equal(2, f.Simulated.Calls);
        await AssertBalanceUntouched(client, t, "released");
    }

    [Fact]
    public async Task Persistent_provider_429_returns_provider_rate_limited_with_retry_after_distinct_from_budget()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        f.Simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited(3)));
        f.Simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited(3)));
        var client = f.ClientWith(t.Token(f));

        var r = await client.PostMessages(Msg());

        Assert.Equal(429, r.Status);
        Assert.Equal("provider_rate_limited", r.ErrorCode);
        Assert.Equal("provider_rate_limited", r.Header("x-orbita-error-code"));
        Assert.Equal("3", r.Header("retry-after"));
        Assert.Equal("rate_limit_error", r.Body.GetProperty("error").GetProperty("type").GetString());
        await AssertBalanceUntouched(client, t, "released");
    }

    [Fact]
    public async Task Non_transient_provider_error_is_a_single_call()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        f.Simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderError()));

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg());

        Assert.Equal("provider_error", r.ErrorCode);
        Assert.Equal(1, f.Simulated.Calls);
    }

    [Fact]
    public async Task Unexpected_adapter_exception_is_502_not_500_and_releases_the_reservation()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        f.Simulated.Enqueue(new HttpRequestException("falha de conexão"));
        var client = f.ClientWith(t.Token(f));

        var r = await client.PostMessages(Msg());

        Assert.Equal(502, r.Status);
        Assert.Equal("provider_error", r.ErrorCode);
        Assert.DoesNotContain("falha de conexão", r.Raw);
        await AssertBalanceUntouched(client, t, "released");
    }

    [Fact]
    public async Task Provider_rate_limit_retry_waits_the_provider_retry_after_up_to_the_cap()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory(new() { ["Orbita:Resilience:RetryAfterCap"] = "00:00:00.400" });
        var stamps = new List<DateTime>();
        f.Simulated.OnCall = () => { stamps.Add(DateTime.UtcNow); return Task.CompletedTask; };
        f.Simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited(60)));
        f.Simulated.Enqueue(null);

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg());

        Assert.Equal(200, r.Status);
        var waited = stamps[1] - stamps[0];
        Assert.InRange(waited.TotalMilliseconds, 380, 3000); // esperou o teto (0,4 s), não os 60 s do Provedor
    }

    [Theory]
    [InlineData("Orbita:Resilience:MaxRetries", "2")]
    [InlineData("Orbita:Resilience:ProviderTimeout", "00:00:00")]
    [InlineData("Orbita:Resilience:RetryAfterCap", "-00:00:01")]
    public void Invalid_resilience_option_prevents_startup_citing_it(string key, string value)
    {
        using var f = new GatewayFactory(extraConfig: new() { [key] = value });

        var ex = Record.Exception(() => f.CreateClient());

        Assert.NotNull(ex);
        Assert.Contains(key.Split(':')[^1], BudgetTests.Flatten(ex));
    }
}
