using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Uma linha de auditoria por Pedido autenticado, sem conteúdo, atômica com a Liquidação (ADR-004).</summary>
public class AuditTrailTests
{
    /// <summary>Catálogo padrão (Ana e Bruno do seed, com saldo de sobra).</summary>
    private static GatewayFactory Factory(Dictionary<string, string?>? more = null) => new(extraConfig: more);

    /// <summary>1 USD por token: saldos redondos, para os Tenants temporários.</summary>
    private static GatewayFactory Priced(Dictionary<string, string?>? more = null) => new(extraConfig: BudgetConfig.OneUsdPerOutputToken(more));

    private static async Task<JsonElement> Row(string tenant, ApiResult r)
    {
        var id = r.Header("x-orbita-request-id") ?? r.RequestId!;
        var json = await AuditSamples.RowJsonAsync(tenant, id);
        Assert.NotNull(json);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static string? Str(JsonElement row, string name) => row.GetProperty(name).ValueKind == JsonValueKind.Null ? null : row.GetProperty(name).GetString();

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 50; i++) { if (await condition()) return; await Task.Delay(100); }
        Assert.True(await condition());
    }

    // ---- 3.3 / 3.5: uma linha por desfecho

    [Fact]
    public async Task A_served_request_writes_an_ok_row_with_route_cost_and_user()
    {
        using var f = Factory();
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: "Resuma a ata"));

        var row = await Row("vertice", r);

        Assert.Equal("ok", Str(row, "status"));
        Assert.Equal("vertice", Str(row, "tenant_id"));
        Assert.Equal(GatewayFactoryAna.Sub, Str(row, "user_id"));
        Assert.NotEqual(JsonValueKind.Null, row.GetProperty("team_id").ValueKind);
        Assert.Equal("orbita-economico", Str(row, "alias"));
        Assert.Equal("simulated", Str(row, "provider"));
        Assert.Equal("alias_explicito", Str(row, "route_reason"));
        Assert.Equal(r.Body.GetProperty("usage").GetProperty("input_tokens").GetInt32(), row.GetProperty("tokens_in").GetInt32());
        Assert.Equal(r.Body.GetProperty("usage").GetProperty("output_tokens").GetInt32(), row.GetProperty("tokens_out").GetInt32());
        Assert.True(row.GetProperty("cost_usd").GetDecimal() >= 0);
        Assert.Null(Str(row, "error_code"));
        Assert.Equal("Dev", Str(row, "frente"));
    }

    [Fact]
    public async Task The_route_in_the_row_matches_the_route_headers()
    {
        using var f = Factory();
        var r = await f.ClientWith(f.Issuer.Bruno()).PostMessages(RoutingHelpers.Request("orbita-auto", tools: true));

        var row = await Row("acme", r);

        Assert.Equal(r.RouteAlias(), Str(row, "alias"));
        Assert.Equal("uso_de_tools", Str(row, "route_reason"));
    }

    [Fact]
    public async Task Front_is_Office_for_the_office_client_and_null_when_the_application_is_not_in_the_table()
    {
        using var f = Factory();
        var office = await f.ClientWith(f.Issuer.Ana("orbita-office")).PostMessages(ApiHelpers.Message());
        var direct = await f.ClientWith(f.Issuer.Ana("claude-code")).PostMessages(ApiHelpers.Message());

        Assert.Equal("Office", Str(await Row("vertice", office), "frente"));
        Assert.Null(Str(await Row("vertice", direct), "frente"));
    }

    [Fact]
    public async Task A_refused_request_writes_a_blocked_row_with_the_error_code()
    {
        using var f = Factory();
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message("orbita-premium"));

        var row = await Row("vertice", r);

        Assert.Equal(403, r.Status);
        Assert.Equal("bloqueado", Str(row, "status"));
        Assert.Equal("alias_not_allowed", Str(row, "error_code"));
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task A_malformed_body_is_audited_without_alias_provider_or_route()
    {
        using var f = Factory();
        var client = f.ClientWith(f.Issuer.Ana());
        var response = await client.PostAsync("/v1/messages", new StringContent("isto não é json", System.Text.Encoding.UTF8, "application/json"));
        var r = await ApiHelpers.Read(response);

        var row = await Row("vertice", r);

        Assert.Equal(400, r.Status);
        Assert.Equal("bloqueado", Str(row, "status"));
        Assert.Equal("invalid_request", Str(row, "error_code"));
        Assert.Null(Str(row, "alias"));
        Assert.Null(Str(row, "provider"));
        Assert.Null(Str(row, "route_reason"));
    }

    [Fact]
    public async Task An_unknown_alias_is_audited_without_route()
    {
        using var f = Factory();
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message("claude-haiku-5-5"));

        var row = await Row("vertice", r);

        Assert.Equal("unknown_model", Str(row, "error_code"));
        Assert.Null(Str(row, "alias"));
    }

    [Fact]
    public async Task An_unprovisioned_user_is_audited_with_null_team_and_user()
    {
        using var f = Factory();
        var token = f.Issuer.Token(Guid.NewGuid().ToString(), "vertice");
        var r = await f.ClientWith(token).PostMessages(ApiHelpers.Message());

        var row = await Row("vertice", r);

        Assert.Equal(403, r.Status);
        Assert.Equal("user_not_provisioned", Str(row, "error_code"));
        Assert.Null(Str(row, "user_id"));
        Assert.Equal(JsonValueKind.Null, row.GetProperty("team_id").ValueKind);
    }

    [Theory]
    [InlineData("provider_error", 502, "erro")]
    [InlineData("provider_timeout", 504, "erro")]
    [InlineData("provider_rate_limited", 429, "erro")]
    public async Task A_provider_failure_writes_an_error_row_with_route_and_provider(string code, int status, string auditStatus)
    {
        using var f = Factory();
        f.Simulated.FailWith = code switch
        {
            "provider_error" => CanonicalError.ProviderError(),
            "provider_timeout" => CanonicalError.ProviderTimeout(),
            _ => CanonicalError.ProviderRateLimited(1),
        };
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message());

        var row = await Row("vertice", r);

        Assert.Equal(status, r.Status);
        Assert.Equal(auditStatus, Str(row, "status"));
        Assert.Equal(code, Str(row, "error_code"));
        Assert.Equal("orbita-economico", Str(row, "alias"));
        Assert.Equal("simulated", Str(row, "provider"));
    }

    [Fact]
    public async Task A_request_blocked_by_the_rate_limit_is_audited_and_has_no_reservation()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Priced(new() { ["Orbita:Limits:RequestsPerWindow"] = "1" });
        var client = f.ClientWith(t.Token(f));

        var first = await client.PostMessages(ApiHelpers.Message(maxTokens: 1));
        var second = await client.PostMessages(ApiHelpers.Message(maxTokens: 1));

        var row = await Row(t.Id, second);
        Assert.Equal(200, first.Status);
        Assert.Equal(429, second.Status);
        Assert.Equal("bloqueado", Str(row, "status"));
        Assert.Equal("rate_limited", Str(row, "error_code"));
        Assert.Equal(1, await t.CountAsync()); // só a Reserva do primeiro
    }

    [Fact]
    public async Task Client_cancellation_writes_an_error_row_and_releases_the_reservation()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        var started = new TaskCompletionSource();
        f.Simulated.OnCall = () => { started.TrySetResult(); return Task.CompletedTask; };
        f.Simulated.Delay = TimeSpan.FromSeconds(30);
        using var cts = new CancellationTokenSource();

        var call = f.ClientWith(t.Token(f)).PostAsJsonAsync("/v1/messages", ApiHelpers.Message(maxTokens: 10), cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        await Eventually(async () => await t.CountAsync("state = 'released'") == 1);
        await Eventually(async () => await t.ScalarAsync<long>($"SELECT COUNT(*) FROM audit_log WHERE tenant_id = '{t.Id}' AND status = 'erro' AND error_code = 'client_cancelled'") == 1);
    }

    // ---- 3.4: o que não gera linha

    [Fact]
    public async Task Unauthenticated_requests_and_the_read_endpoints_write_no_row()
    {
        using var f = Factory();
        var anonymous = f.CreateClient();
        var authed = f.ClientWith(f.Issuer.Ana());

        await anonymous.PostMessages(ApiHelpers.Message());
        await f.ClientWith("token.invalido.xyz").PostMessages(ApiHelpers.Message());
        await authed.GetModels();
        await authed.GetUsage();

        Assert.Equal(0, f.AuditFailure.Attempts);
    }

    // ---- 3.5 / 3.6: contagem e ausência de conteúdo

    [Fact]
    public async Task Masked_occurrences_are_stored_as_counts_only()
    {
        using var f = Factory();
        var cpf1 = AuditSamples.Cpf(61);
        var cpf2 = AuditSamples.Cpf(62);
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: $"{cpf1} {cpf2} fulano.secreto@example.com"));

        var row = await Row("vertice", r);

        var counts = row.GetProperty("masked_counts");
        Assert.Equal(2, counts.GetProperty("cpf").GetInt32());
        Assert.Equal(1, counts.GetProperty("email").GetInt32());
        var raw = row.GetRawText();
        Assert.DoesNotContain(cpf1, raw);
        Assert.DoesNotContain("fulano.secreto", raw);
    }

    [Fact]
    public async Task No_column_of_an_served_or_refused_row_contains_the_content()
    {
        using var f = Factory();
        const string secret = "segredo-do-teste-123";
        var served = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: secret));
        var refused = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message("orbita-premium", secret));

        Assert.DoesNotContain(secret, (await Row("vertice", served)).GetRawText());
        Assert.DoesNotContain(secret, (await Row("vertice", refused)).GetRawText());
    }

    // ---- 5: falha na gravação

    [Fact]
    public async Task A_blocked_request_fails_closed_with_503_audit_unavailable_and_is_not_retried()
    {
        using var f = Factory();
        f.AuditFailure.Failures = int.MaxValue;

        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message("orbita-premium"));

        Assert.Equal(503, r.Status);
        Assert.Equal("audit_unavailable", r.ErrorCode);
        Assert.Equal("audit_unavailable", r.Header("x-orbita-error-code"));
        Assert.NotNull(r.RequestId);
        Assert.DoesNotContain("falha injetada", r.Raw);
        Assert.Equal(0, f.Simulated.Calls);
        Assert.Equal(1, f.AuditFailure.Attempts);
    }

    [Fact]
    public async Task A_served_request_retries_the_audit_once_and_needs_no_contingency()
    {
        using var f = Factory();
        f.AuditFailure.Failures = 1;

        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message());

        Assert.Equal(200, r.Status);
        Assert.Equal("ok", Str(await Row("vertice", r), "status"));
        Assert.Equal(2, f.AuditFailure.Attempts);
        Assert.DoesNotContain(f.Logs.Lines, l => l.Contains("audit_contingency"));
    }

    [Fact]
    public async Task A_served_request_keeps_its_response_when_the_audit_keeps_failing_and_logs_the_contingency()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        f.AuditFailure.Failures = int.MaxValue;
        const string secret = "segredo-da-contingencia";

        var r = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(text: secret, maxTokens: 10));

        Assert.Equal(200, r.Status);
        Assert.Equal(2, f.AuditFailure.Attempts);
        Assert.Null(await AuditSamples.RowJsonAsync(t.Id, r.Header("x-orbita-request-id")!));
        // Liquidação e auditoria falham juntas: a Reserva continua em aberto (vence sozinha) e o gasto não conta.
        Assert.Equal(1, await t.CountAsync("state = 'open'"));
        Assert.Equal(0, await t.CountAsync("state = 'settled'"));
        var line = Assert.Single(f.Logs.Lines, l => l.Contains("audit_contingency"));
        Assert.Contains("[Critical]", line);
        Assert.Contains(r.Header("x-orbita-request-id")!, line);
        Assert.Contains("cost_usd=", line);
        Assert.DoesNotContain(secret, string.Join('\n', f.Logs.Lines));
    }

    [Fact]
    public async Task The_settlement_and_the_audit_row_are_atomic()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        var client = f.ClientWith(t.Token(f));

        var ok = await client.PostMessages(ApiHelpers.Message(maxTokens: 10));

        Assert.Equal(200, ok.Status);
        Assert.Equal(1, await t.CountAsync("state = 'settled'"));
        var row = await Row(t.Id, ok);
        var settled = await t.ScalarAsync<decimal>($"SELECT settled_usd FROM budget_reservations WHERE tenant_id = '{t.Id}'");
        Assert.Equal(settled, row.GetProperty("cost_usd").GetDecimal());
    }

    [Fact]
    public async Task A_provider_error_with_the_audit_failing_once_keeps_the_original_error_and_writes_the_row()
    {
        using var f = Factory();
        f.Simulated.FailWith = CanonicalError.ProviderError();
        f.AuditFailure.Failures = 1;

        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message());

        Assert.Equal(502, r.Status);
        Assert.Equal("erro", Str(await Row("vertice", r), "status"));
        Assert.DoesNotContain(f.Logs.Lines, l => l.Contains("audit_contingency"));
    }

    [Theory]
    [InlineData("provider_error", 502)]
    [InlineData("provider_timeout", 504)]
    [InlineData("provider_rate_limited", 429)]
    public async Task A_provider_failure_with_the_audit_down_returns_the_original_error_never_503(string code, int status)
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        f.Simulated.FailWith = code switch
        {
            "provider_error" => CanonicalError.ProviderError(),
            "provider_timeout" => CanonicalError.ProviderTimeout(),
            _ => CanonicalError.ProviderRateLimited(1),
        };
        f.AuditFailure.Failures = int.MaxValue;

        var r = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10));

        Assert.Equal(status, r.Status);
        Assert.Equal(code, r.ErrorCode);
        Assert.Equal(2, f.AuditFailure.Attempts);
        Assert.Null(await AuditSamples.RowJsonAsync(t.Id, r.RequestId!));
        Assert.Single(f.Logs.Lines, l => l.Contains("audit_contingency") && l.Contains($"error_code={code}"));
        Assert.Equal(1, await t.CountAsync("state = 'open'")); // vence sozinha
    }

    [Fact]
    public async Task A_blocked_request_by_the_rate_limit_with_the_audit_down_fails_closed_after_one_attempt()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Priced(new() { ["Orbita:Limits:RequestsPerWindow"] = "1" });
        var client = f.ClientWith(t.Token(f));
        Assert.Equal(200, (await client.PostMessages(ApiHelpers.Message(maxTokens: 1))).Status);
        f.AuditFailure.Reset();
        f.AuditFailure.Failures = int.MaxValue;

        var r = await client.PostMessages(ApiHelpers.Message(maxTokens: 1));

        Assert.Equal(503, r.Status);
        Assert.Equal("audit_unavailable", r.ErrorCode);
        Assert.Equal(1, f.AuditFailure.Attempts);
        Assert.Equal(1, f.Simulated.Calls); // só o primeiro Pedido chegou ao Provedor
    }

    [Fact]
    public async Task A_budget_blocked_request_with_the_audit_down_fails_closed_and_creates_no_reservation()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 1, quota: 1);
        using var f = Priced();
        f.AuditFailure.Failures = int.MaxValue;

        var r = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 5)); // 5 USD > teto de 1

        Assert.Equal(503, r.Status);
        Assert.Equal("audit_unavailable", r.ErrorCode);
        Assert.Equal(1, f.AuditFailure.Attempts);
        Assert.Equal(0, f.Simulated.Calls);
        Assert.Equal(0, await t.CountAsync());
    }

    [Fact]
    public async Task Client_cancellation_with_the_audit_down_keeps_the_reservation_open_until_it_expires_and_the_balance_returns()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(BudgetConfig.Now);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(new() { ["Orbita:Audit:RetryDelay"] = "00:00:00" }), timeProvider: time); // relógio falso não avança a espera da 2ª tentativa
        var started = new TaskCompletionSource();
        f.Simulated.OnCall = () => { started.TrySetResult(); return Task.CompletedTask; };
        f.Simulated.Delay = TimeSpan.FromSeconds(30);
        f.AuditFailure.Failures = int.MaxValue;
        using var cts = new CancellationTokenSource();

        var call = f.ClientWith(t.Token(f)).PostAsJsonAsync("/v1/messages", ApiHelpers.Message(maxTokens: 10), cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await Eventually(async () => f.Logs.Lines.Any(l => l.Contains("audit_contingency") && l.Contains("error_code=client_cancelled")));

        // Sem a auditoria a Reserva não é liberada: continua aberta e ocupa saldo até vencer...
        Assert.Equal(1, await t.CountAsync("state = 'open'"));
        Assert.Equal(0, await t.CountAsync("state = 'released'"));
        var ledger = f.Services.GetRequiredService<Orbita.Gateway.Core.Budget.IBudgetLedger>();
        var during = await ledger.GetUsageAsync(t.Id, t.Sub(), t.Team, 100m, 100m, default);
        Assert.Equal(10m, during.Quota.Reserved);

        // ...e vencida, o saldo volta sozinho e o custo do Pedido nunca entra no gasto.
        time.Advance(TimeSpan.FromMinutes(10));
        var after = await ledger.GetUsageAsync(t.Id, t.Sub(), t.Team, 100m, 100m, default);
        Assert.Equal(0m, after.Quota.Reserved);
        Assert.Equal(0m, after.Quota.Spent);
    }

    [Fact]
    public async Task A_provider_failure_with_the_audit_down_returns_the_balance_after_the_reservation_expires()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(BudgetConfig.Now);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(new() { ["Orbita:Audit:RetryDelay"] = "00:00:00" }), timeProvider: time); // relógio falso não avança a espera da 2ª tentativa
        f.Simulated.FailWith = CanonicalError.ProviderError();
        f.AuditFailure.Failures = int.MaxValue;

        var r = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10));
        var ledger = f.Services.GetRequiredService<Orbita.Gateway.Core.Budget.IBudgetLedger>();
        Assert.Equal(502, r.Status);
        Assert.Equal(10m, (await ledger.GetUsageAsync(t.Id, t.Sub(), t.Team, 100m, 100m, default)).Quota.Reserved);

        time.Advance(TimeSpan.FromMinutes(10));

        var usage = await ledger.GetUsageAsync(t.Id, t.Sub(), t.Team, 100m, 100m, default);
        Assert.Equal(0m, usage.Quota.Reserved);
        Assert.Equal(0m, usage.Quota.Spent);
    }

    [Fact]
    public async Task The_log_says_the_audit_was_not_recorded_when_the_write_failed_and_the_status_otherwise()
    {
        await using var t = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        var served = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 5));
        f.AuditFailure.Failures = int.MaxValue;
        var blocked = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message("orbita-premium"));
        var contingency = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 5));

        Assert.Equal(503, blocked.Status);
        Assert.Equal(200, contingency.Status);
        Assert.Contains(f.Logs.Lines, l => l.Contains(served.Header("x-orbita-request-id")!) && l.Contains("audit_status=ok") && l.Contains("audit_not_recorded=False"));
        Assert.Contains(f.Logs.Lines, l => l.Contains(blocked.Header("x-orbita-request-id")!) && l.Contains("audit_status=nao_gravada") && l.Contains("audit_not_recorded=True"));
        Assert.Contains(f.Logs.Lines, l => l.Contains(contingency.Header("x-orbita-request-id")!) && l.Contains("audit_status=nao_gravada"));
    }

    [Fact]
    public async Task A_request_over_the_context_limit_is_audited_as_blocked_with_the_error_code()
    {
        using var f = new GatewayFactory(extraConfig: new() { ["Orbita:Models:0:MaxInputTokens"] = "2000" });
        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(RoutingHelpers.Request("orbita-economico", chars: 9000));

        var row = await Row("vertice", r);

        Assert.Equal(400, r.Status);
        Assert.Equal("bloqueado", Str(row, "status"));
        Assert.Equal("context_too_large", Str(row, "error_code"));
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task A_request_over_the_budget_is_audited_as_blocked_with_the_error_code_and_no_reservation()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 1, quota: 1);
        using var f = Priced();

        var r = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 5));

        var row = await Row(t.Id, r);
        Assert.Equal(429, r.Status);
        Assert.Equal("bloqueado", Str(row, "status"));
        Assert.Equal("budget_exceeded", Str(row, "error_code"));
        Assert.Equal(0, await t.CountAsync());
    }

    // ---- 6: concorrência, instâncias

    [Fact]
    public async Task Twenty_parallel_requests_from_different_users_write_exactly_twenty_rows()
    {
        await using var t = await TempTenant.CreateAsync(1000, 1000, users: 20);
        using var f = Priced();
        var calls = Enumerable.Range(0, 20).Select(i => f.ClientWith(t.Token(f, i)).PostMessages(ApiHelpers.Message(maxTokens: 1))).ToList();

        var results = await Task.WhenAll(calls);

        Assert.All(results, r => Assert.Equal(200, r.Status));
        var rows = await t.ScalarAsync<long>($"SELECT COUNT(DISTINCT request_id) FROM audit_log WHERE tenant_id = '{t.Id}'");
        Assert.Equal(20, rows);
        Assert.Equal(20, await AuditSamples.CountAsync(t.Id));
    }

    [Fact]
    public async Task Two_gateway_instances_write_their_own_rows_and_never_share_the_token_map()
    {
        using var a = Factory();
        using var b = Factory();
        var cpfA = AuditSamples.Cpf(71);
        var cpfB = AuditSamples.Cpf(72);

        var results = await Task.WhenAll(
            a.ClientWith(a.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: $"CPF {cpfA}")),
            b.ClientWith(b.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: $"CPF {cpfB}")));

        Assert.Contains(cpfA, results[0].Body.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Contains(cpfB, results[1].Body.GetProperty("content")[0].GetProperty("text").GetString());
        foreach (var r in results) Assert.Single(await AuditSamples.RowsJsonAsync("vertice", r.Header("x-orbita-request-id")!));
    }
}

internal static class GatewayFactoryAna
{
    public static string Sub => "a0000000-0000-4000-8000-000000000001";
}
