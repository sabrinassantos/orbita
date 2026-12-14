using System.Net.Http.Json;
using Microsoft.Extensions.Time.Testing;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Orçamento contra o Postgres real: 1 USD por token, então a Reserva é <c>max_tokens</c> em USD.</summary>
public class BudgetTests
{
    private static object Msg(int max, string model = "orbita-economico", string text = "Olá, mundo") => ApiHelpers.Message(model, text, max);

    private static GatewayFactory Factory(Dictionary<string, string?>? more = null, TimeProvider? time = null) =>
        new(extraConfig: BudgetConfig.OneUsdPerOutputToken(more), timeProvider: time);

    [Fact]
    public async Task Reservation_exists_in_the_database_before_the_provider_is_called()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 100, quota: 100);
        using var f = Factory();
        long openDuringCall = -1;
        decimal reservedDuringCall = -1;
        f.Simulated.OnCall = async () =>
        {
            openDuringCall = await t.CountAsync("state = 'open'");
            reservedDuringCall = await t.ScalarAsync<decimal>($"SELECT COALESCE(SUM(reserved_usd), 0) FROM budget_reservations WHERE tenant_id = '{t.Id}'");
        };

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(10));

        Assert.Equal(200, r.Status);
        Assert.Equal(1, openDuringCall);
        Assert.Equal(10m, reservedDuringCall);
    }

    [Fact]
    public async Task Reservation_is_estimated_input_plus_max_tokens_at_the_catalog_prices()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerToken());
        // 30 caracteres ÷ 3 = 10 tokens estimados; max_tokens 7.
        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(7, text: new string('a', 30)));

        Assert.Equal(200, r.Status);
        Assert.Equal(17m, await t.ScalarAsync<decimal>($"SELECT reserved_usd FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
    }

    [Theory]
    [InlineData("unknown_model")]
    [InlineData("alias_not_allowed")]
    [InlineData("context_too_large")]
    [InlineData("streaming_not_supported")]
    [InlineData("invalid_request")]
    public async Task Requests_refused_before_the_reservation_create_none(string code)
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        await t.AddUserAsync(premium: false);
        var extra = new Dictionary<string, string?> { ["Orbita:Models:0:MaxInputTokens"] = "2" };
        using var f = Factory(extra);
        var client = f.ClientWith(t.Token(f, user: code == "alias_not_allowed" ? 1 : 0));

        var r = code switch
        {
            "unknown_model" => await client.PostMessages(Msg(5, model: "claude-haiku-5-5")),
            "alias_not_allowed" => await client.PostMessages(Msg(5, model: "orbita-premium")),
            "context_too_large" => await client.PostMessages(Msg(5, text: new string('a', 600))),
            "streaming_not_supported" => await client.PostMessages(ApiHelpers.Message(stream: true)),
            _ => await client.PostMessages(new { model = "orbita-economico", messages = new[] { new { role = "user", content = "x" } } }),
        };

        Assert.Equal(code, r.ErrorCode);
        Assert.Equal(0, await t.CountAsync());
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task Twenty_parallel_requests_against_a_team_cap_for_five_give_exactly_five_ok()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 50, quota: 1000, users: 4);
        using var f = Factory();
        f.Simulated.Delay = TimeSpan.FromMilliseconds(600); // nenhuma Liquidação devolve saldo antes de todas as Reservas decidirem
        var clients = Enumerable.Range(0, 4).Select(i => f.ClientWith(t.Token(f, i))).ToArray();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => clients[i % 4].PostMessages(Msg(10))));

        Assert.Equal(5, results.Count(r => r.Status == 200));
        Assert.Equal(15, results.Count(r => r.Status == 429 && r.ErrorCode == "budget_exceeded"));
        Assert.Equal(5, await t.CountAsync());
        Assert.True(await t.ScalarAsync<decimal>($"SELECT SUM(reserved_usd) FROM budget_reservations WHERE tenant_id = '{t.Id}'") <= 50m);
        Assert.Equal(5, f.Simulated.Calls);
    }

    [Fact]
    public async Task Twenty_parallel_requests_against_a_user_quota_for_five_give_exactly_five_ok()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10_000, quota: 50);
        using var f = Factory();
        f.Simulated.Delay = TimeSpan.FromMilliseconds(600);
        var client = f.ClientWith(t.Token(f));

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => client.PostMessages(Msg(10))));

        Assert.Equal(5, results.Count(r => r.Status == 200));
        Assert.Equal(15, results.Count(r => r.Status == 429 && r.ErrorCode == "budget_exceeded"));
        Assert.All(results.Where(r => r.Status == 429), r => Assert.Equal("quota", r.Body.GetProperty("error").GetProperty("limit").GetString()));
    }

    [Fact]
    public async Task Two_users_of_the_same_team_exhaust_the_cap_together_with_individual_quota_left()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 20, quota: 100, users: 2);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(0), 10, BudgetConfig.Now);
        await t.SeedSpentAsync(t.Sub(1), 10, BudgetConfig.Now);

        var r = await f.ClientWith(t.Token(f, 0)).PostMessages(Msg(1));

        Assert.Equal(429, r.Status);
        Assert.Equal("budget_exceeded", r.ErrorCode);
        Assert.Equal("team_cap", r.Body.GetProperty("error").GetProperty("limit").GetString());
        Assert.Equal("budget_exceeded", r.Header("x-orbita-error-code"));
        Assert.Null(r.Header("retry-after"));
        Assert.Equal(0, f.Simulated.Calls);
        Assert.Equal(2, await t.CountAsync());
    }

    [Fact]
    public async Task Exhausted_quota_blocks_with_the_quota_limit_while_the_team_has_room()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 1000, quota: 10);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(1));

        Assert.Equal("budget_exceeded", r.ErrorCode);
        Assert.Equal("quota", r.Body.GetProperty("error").GetProperty("limit").GetString());
    }

    [Fact]
    public async Task Reservation_that_closes_exactly_at_one_hundred_percent_is_accepted()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 1000, quota: 100);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), 90, BudgetConfig.Now);

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(10));

        Assert.Equal(200, r.Status);
        Assert.Equal("quota=100", r.Header("x-orbita-budget-warning"));
    }

    [Fact]
    public async Task Another_tenant_with_an_exhausted_team_does_not_interfere()
    {
        await using var full = await TempTenant.CreateAsync(teamCap: 10, quota: 100);
        await using var free = await TempTenant.CreateAsync(teamCap: 1000, quota: 100);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await full.SeedSpentAsync(full.Sub(), 10, BudgetConfig.Now);

        var blocked = await f.ClientWith(full.Token(f)).PostMessages(Msg(1));
        var ok = await f.ClientWith(free.Token(f)).PostMessages(Msg(1));

        Assert.Equal(429, blocked.Status);
        Assert.Equal(200, ok.Status);
    }

    [Theory]
    [InlineData(75, 85, "quota=85")]
    [InlineData(69, null, null)]
    public async Task Warning_header_follows_the_committed_percentage_of_the_quota(int spent, int? _, string? expected)
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10_000, quota: 100);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), spent, BudgetConfig.Now);

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(10));

        Assert.Equal(200, r.Status);
        Assert.Equal(expected, r.Header("x-orbita-budget-warning"));
    }

    [Fact]
    public async Task The_closest_limit_is_named_in_the_warning()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 100, quota: 100, users: 2);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(0), 72, BudgetConfig.Now); // Cota de 0: 72 + 10 = 82%
        await t.SeedSpentAsync(t.Sub(1), 13, BudgetConfig.Now); // Teto: 85 + 10 = 95%

        var r = await f.ClientWith(t.Token(f, 0)).PostMessages(Msg(10));

        Assert.Equal("team_cap=95", r.Header("x-orbita-budget-warning"));
    }

    [Fact]
    public async Task Warning_percent_comes_from_configuration()
    {
        await using var t = await TempTenant.CreateAsync(10_000, 100);
        using var f = Factory(new() { ["Orbita:Budget:WarnPercent"] = "50" });

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(50));

        Assert.Equal("quota=50", r.Header("x-orbita-budget-warning"));
    }

    [Fact]
    public async Task Error_responses_do_not_carry_the_budget_warning()
    {
        await using var t = await TempTenant.CreateAsync(10_000, 100);
        using var f = Factory();

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(5, model: "inexistente"));

        Assert.Null(r.Header("x-orbita-budget-warning"));
    }

    [Fact]
    public async Task BudgetBlocking_off_lets_the_request_through_with_the_warning_and_records_the_reservation()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10, quota: 1000);
        using var f = Factory(new() { ["FeatureManagement:BudgetBlocking"] = "false" }, new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(5));

        Assert.Equal(200, r.Status);
        Assert.Equal("team_cap=150", r.Header("x-orbita-budget-warning"));
        Assert.Equal(1, await t.CountAsync("request_id NOT LIKE 'seed_%'"));
    }

    [Fact]
    public async Task BudgetBlocking_on_blocks_the_same_state()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10, quota: 1000);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);

        var r = await f.ClientWith(t.Token(f)).PostMessages(Msg(5));

        Assert.Equal("budget_exceeded", r.ErrorCode);
    }

    [Fact]
    public async Task Settlement_replaces_the_reservation_by_the_real_cost_and_returns_the_difference()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        var client = f.ClientWith(t.Token(f));

        var r = await client.PostMessages(Msg(10)); // custo real: 4 palavras de saída = 4 USD

        Assert.Equal(200, r.Status);
        Assert.Equal("settled", await t.ScalarAsync<string>($"SELECT state FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
        Assert.Equal(4m, await t.ScalarAsync<decimal>($"SELECT settled_usd FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
        var usage = await client.GetUsage();
        Assert.Equal(4m, usage.Body.GetProperty("quota").GetProperty("spent_usd").GetDecimal());
        Assert.Equal(0m, usage.Body.GetProperty("quota").GetProperty("reserved_usd").GetDecimal());
    }

    [Fact]
    public async Task Cost_comes_from_the_core_even_when_the_provider_reports_usage_in_its_own_counters()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        f.Simulated.UsageInAdditionalCounts = true;

        await f.ClientWith(t.Token(f)).PostMessages(Msg(10));

        Assert.Equal(4m, await t.ScalarAsync<decimal>($"SELECT settled_usd FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
    }

    [Fact]
    public async Task Cache_tokens_are_charged_at_the_input_price_with_a_warning_log_without_content()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerToken());
        f.Simulated.CacheReadTokens = 100;

        await f.ClientWith(t.Token(f)).PostMessages(Msg(10, text: "conteudo-secreto-xyz"));

        // 1 palavra de entrada + 100 de cache + 3 de saída ("Resposta simulada: conteudo-secreto-xyz")
        Assert.Equal(104m, await t.ScalarAsync<decimal>($"SELECT settled_usd FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
        var line = Assert.Single(f.Logs.Lines, l => l.Contains("tokens de cache"));
        Assert.Contains("[Warning]", line);
        Assert.Contains("cache_tokens=100", line);
        Assert.DoesNotContain("conteudo-secreto-xyz", line);
    }

    [Fact]
    public async Task Provider_error_releases_the_reservation_and_the_balance_is_as_before()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        f.Simulated.FailWith = Orbita.Gateway.Core.Errors.CanonicalError.ProviderError();
        var client = f.ClientWith(t.Token(f));

        var r = await client.PostMessages(Msg(10));

        Assert.Equal(502, r.Status);
        Assert.Equal("released", await t.ScalarAsync<string>($"SELECT state FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
        var usage = await client.GetUsage();
        Assert.Equal(0m, usage.Body.GetProperty("team_cap").GetProperty("spent_usd").GetDecimal());
        Assert.Equal(0m, usage.Body.GetProperty("team_cap").GetProperty("reserved_usd").GetDecimal());
    }

    [Fact]
    public async Task Client_cancellation_releases_the_reservation()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Factory();
        var started = new TaskCompletionSource();
        f.Simulated.OnCall = () => { started.TrySetResult(); return Task.CompletedTask; };
        f.Simulated.Delay = TimeSpan.FromSeconds(30);
        var client = f.ClientWith(t.Token(f));
        using var cts = new CancellationTokenSource();

        var call = client.PostAsJsonAsync("/v1/messages", Msg(10), cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        await Eventually(async () => await t.CountAsync("state = 'released'") == 1);
        Assert.Equal(0, await t.CountAsync("state = 'open'"));
    }

    [Fact]
    public async Task Reservation_left_by_a_crashed_gateway_expires_and_frees_the_balance()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10, quota: 100);
        var time = new FakeTimeProvider(BudgetConfig.Now);
        using var f = Factory(time: time);
        // Uma instância caiu entre a Reserva e a Liquidação: a Reserva de 10 USD ficou em aberto, vigente por 5 minutos.
        await t.SeedOpenAsync(t.Sub(), 10, BudgetConfig.Now, BudgetConfig.Now.AddMinutes(5));
        var client = f.ClientWith(t.Token(f));

        var whileValid = await client.PostMessages(Msg(5));
        time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        var afterExpiry = await client.PostMessages(Msg(5));

        Assert.Equal("budget_exceeded", whileValid.ErrorCode);
        Assert.Equal(200, afterExpiry.Status);
    }

    [Fact]
    public async Task Reservation_crossing_the_month_boundary_counts_in_the_month_it_was_created()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 59, 58, TimeSpan.Zero));
        using var f = Factory(time: time);
        f.Simulated.OnCall = () => { time.Advance(TimeSpan.FromSeconds(5)); return Task.CompletedTask; }; // a Liquidação cai em 01/01
        var client = f.ClientWith(t.Token(f));

        var r = await client.PostMessages(Msg(10));
        var january = await client.GetUsage();

        Assert.Equal(200, r.Status);
        Assert.Equal("2026-12-01", await t.ScalarAsync<string>($"SELECT to_char(period, 'YYYY-MM-DD') FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
        Assert.Equal(4m, await t.ScalarAsync<decimal>($"SELECT settled_usd FROM budget_reservations WHERE tenant_id = '{t.Id}'"));
        Assert.Equal(0m, january.Body.GetProperty("quota").GetProperty("spent_usd").GetDecimal());
        Assert.StartsWith("2027-01-01T00:00:00", january.Body.GetProperty("period").GetProperty("start").GetString());
    }

    [Fact]
    public async Task A_new_month_starts_with_the_balance_back()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10, quota: 10);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero));
        using var f = Factory(time: time);
        await t.SeedSpentAsync(t.Sub(), 10, time.GetUtcNow());
        var client = f.ClientWith(t.Token(f));

        var december = await client.PostMessages(Msg(1));
        time.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 0, 1, TimeSpan.Zero));
        var january = await client.PostMessages(Msg(1));

        Assert.Equal(429, december.Status);
        Assert.Equal(200, january.Status);
    }

    [Fact]
    public async Task Request_log_carries_budget_metadata_and_never_the_prompt()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000);
        using var f = Factory();

        await f.ClientWith(t.Token(f)).PostMessages(Msg(10, text: "texto-confidencial-abc"));

        var line = Assert.Single(f.Logs.Lines, l => l.Contains("request_id=req_") && l.Contains($"tenant_id={t.Id}"));
        Assert.Contains("reserved_usd=10", line);
        Assert.Contains("cost_usd=", line);
        Assert.DoesNotContain("texto-confidencial-abc", string.Join("\n", f.Logs.Lines));
    }

    [Fact]
    public async Task Blocked_request_logs_the_exceeded_limit()
    {
        await using var t = await TempTenant.CreateAsync(10, 1000);
        using var f = Factory(time: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);

        await f.ClientWith(t.Token(f)).PostMessages(Msg(1));

        Assert.Contains(f.Logs.Lines, l => l.Contains("code=budget_exceeded") && l.Contains("limit=team_cap") && l.Contains("status=429"));
    }

    [Fact]
    public async Task Invalid_reservation_ttl_prevents_startup_citing_both_options()
    {
        using var f = new GatewayFactory(extraConfig: new() { ["Orbita:Budget:ReservationTtl"] = "00:00:30", ["Orbita:Resilience:ProviderTimeout"] = "00:01:00" });

        var ex = Record.Exception(() => f.CreateClient());

        Assert.NotNull(ex);
        var text = Flatten(ex);
        Assert.Contains("ReservationTtl", text);
        Assert.Contains("ProviderTimeout", text);
    }

    internal static async Task Eventually(Func<Task<bool>> condition, int seconds = 5)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }
        Assert.True(await condition(), "A condição não foi atendida a tempo.");
    }

    internal static string Flatten(Exception? ex) => ex is null ? "" : ex.Message + " " + Flatten(ex.InnerException);
}
