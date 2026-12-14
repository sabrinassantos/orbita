using System.Net.Http.Json;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Telemetria do Gateway (spec <c>observability</c>): métricas por Tenant, retries, contingência, traces e ausência de conteúdo.</summary>
public class TelemetryTests
{
    private static GatewayFactory Priced(Dictionary<string, string?>? more = null) => new(extraConfig: BudgetConfig.OneUsdPerOutputToken(more));

    // ---- métricas e isolamento

    [Fact]
    public async Task Two_tenants_produce_separate_measurements_each_with_its_own_tenant_id()
    {
        await using var a = await TempTenant.CreateAsync(100, 100);
        await using var b = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();

        Assert.Equal(200, (await f.ClientWith(a.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10))).Status);
        Assert.Equal(200, (await f.ClientWith(b.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10))).Status);
        Assert.Equal(200, (await f.ClientWith(b.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10))).Status);

        Assert.Equal(1, t.ForTenant(a.Id, "orbita.gateway.requests").Sum(s => s.Value));
        Assert.Equal(2, t.ForTenant(b.Id, "orbita.gateway.requests").Sum(s => s.Value));
        var costA = Assert.Single(t.ForTenant(a.Id, "orbita.gateway.cost"));
        Assert.Equal(("Dev", a.Team.ToString(), a.Sub()), (costA.Tags["frente"], costA.Tags["team_id"], costA.Tags["user_id"]));
        Assert.All(t.ForTenant(a.Id), s => Assert.Equal(a.Id, s.Tags["tenant_id"]));
        Assert.All(t.ForTenant(a.Id, "orbita.gateway.tokens"), s => Assert.Equal(a.Team.ToString(), s.Tags["team_id"]));
    }

    [Fact]
    public async Task A_token_with_an_azp_outside_the_table_is_measured_as_sem_frente()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();

        await f.ClientWith(f.Issuer.Token(tenant.Sub(), tenant.Id, azp: "sdk-direto")).PostMessages(ApiHelpers.Message(maxTokens: 10));

        Assert.All(t.ForTenant(tenant.Id), s => Assert.Equal("sem_frente", s.Tags["frente"]));
        Assert.NotEmpty(t.ForTenant(tenant.Id, "orbita.gateway.requests"));
    }

    // ---- retries do cliente

    [Fact]
    public async Task Only_a_retry_count_above_zero_increments_the_retry_counter_and_every_request_is_served()
    {
        var front = "Retry" + Guid.NewGuid().ToString("N")[..8];
        var azp = "azp-" + front;
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced(new() { [$"Auth:FrontByAzp:{azp}"] = front });
        using var t = new TelemetryCapture();
        var token = f.Issuer.Token(tenant.Sub(), tenant.Id, azp);

        async Task<int> Send(string? header)
        {
            var client = f.ClientWith(token);
            if (header is not null) client.DefaultRequestHeaders.Add("x-stainless-retry-count", header);
            return (await client.PostMessages(ApiHelpers.Message(maxTokens: 10))).Status;
        }

        var statuses = new List<int>();
        foreach (var h in new string?[] { "0", null, "abc", "-3" }) statuses.Add(await Send(h));
        Assert.All(statuses, st => Assert.Equal(200, st));
        Assert.Empty(t.Where(s => s.Instrument == "orbita.gateway.client_retries" && (string?)s.Tags["frente"] == front));

        Assert.Equal(200, await Send("2"));
        var sample = Assert.Single(t.Where(s => s.Instrument == "orbita.gateway.client_retries" && (string?)s.Tags["frente"] == front));
        Assert.Equal(["frente"], sample.Tags.Keys.ToArray());
    }

    // ---- contingência da auditoria

    [Fact]
    public async Task A_persistent_audit_failure_on_a_served_request_increments_the_contingency_counter_once()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        f.AuditFailure.Failures = int.MaxValue;
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(tenant.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10));

        Assert.Equal(200, r.Status);
        Assert.Equal(1, t.ForTenant(tenant.Id, "orbita.gateway.audit_contingency").Sum(s => s.Value));
        Assert.Single(f.Logs.Lines, l => l.Contains("audit_contingency"));
        // O custo é medido mesmo sem linha de auditoria (o Provedor cobrou).
        Assert.Single(t.ForTenant(tenant.Id, "orbita.gateway.cost"));
    }

    [Fact]
    public async Task A_blocked_request_with_the_audit_down_is_a_503_and_not_a_contingency()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        var basic = await tenant.AddUserAsync(premium: false);
        using var f = Priced();
        f.AuditFailure.Failures = int.MaxValue;
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(f.Issuer.Token(basic, tenant.Id)).PostMessages(ApiHelpers.Message("orbita-premium"));

        Assert.Equal("audit_unavailable", r.ErrorCode);
        Assert.Empty(t.ForTenant(tenant.Id, "orbita.gateway.audit_contingency"));
        // A métrica usa o desfecho final, depois do fechamento: o 503 é um erro do Gateway, então o status é "erro".
        Assert.Equal("erro", Assert.Single(t.ForTenant(tenant.Id, "orbita.gateway.requests")).Tags["status"]);
    }

    // ---- caminhos que não passam pelo pipeline completo

    [Fact]
    public async Task A_malformed_json_body_is_measured_as_a_blocked_request_with_an_error_span()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();
        var client = f.ClientWith(tenant.Token(f));

        var response = await client.PostAsync("/v1/messages", new StringContent("{ isto não é json", System.Text.Encoding.UTF8, "application/json"));
        var id = response.Headers.GetValues("x-orbita-request-id").Single();

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        var req = Assert.Single(t.ForTenant(tenant.Id, "orbita.gateway.requests"));
        Assert.Equal("bloqueado", req.Tags["status"]);
        Assert.Single(t.ForTenant(tenant.Id, "orbita.gateway.request.duration"));
        Assert.Empty(t.ForTenant(tenant.Id, "orbita.gateway.tokens"));
        var span = Assert.Single(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        Assert.Equal("invalid_request", TelemetryCapture.Tag(span, "orbita.error_code"));
        Assert.Equal("desconhecido", TelemetryCapture.Tag(span, "orbita.alias_requested"));
    }

    [Fact]
    public async Task An_unauthenticated_request_produces_no_request_span_and_no_tenant_metric()
    {
        using var f = Priced();
        using var t = new TelemetryCapture();

        var response = await f.CreateClient().PostAsJsonAsync("/v1/messages", ApiHelpers.Message());
        var id = response.Headers.GetValues("x-orbita-request-id").Single();

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        Assert.Empty(t.Where(s => s.Instrument == "orbita.gateway.requests" && (s.Tags.GetValueOrDefault("tenant_id") as string) is null));
    }

    // ---- custo, logs e traces

    [Fact]
    public async Task The_cost_metric_equals_the_cost_in_the_audit_row()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(tenant.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10));
        var row = System.Text.Json.JsonDocument.Parse((await AuditSamples.RowJsonAsync(tenant.Id, r.Header("x-orbita-request-id")!))!).RootElement;

        var audited = row.GetProperty("cost_usd").GetDecimal();
        Assert.True(audited > 0);
        Assert.Equal((double)audited, Assert.Single(t.ForTenant(tenant.Id, "orbita.gateway.cost")).Value, 9);
        var tokens = t.ForTenant(tenant.Id, "orbita.gateway.tokens").ToDictionary(s => (string)s.Tags["direction"]!, s => s.Value);
        Assert.Equal((row.GetProperty("tokens_in").GetInt32(), row.GetProperty("tokens_out").GetInt32()), ((int)tokens["input"], (int)tokens["output"]));
    }

    [Fact]
    public async Task The_request_log_is_written_inside_the_trace_of_the_request_span()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(tenant.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10));
        var id = r.Header("x-orbita-request-id")!;

        var span = Assert.Single(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        var log = Assert.Single(f.Logs.Entries, e => e.Line.Contains($"request_id={id}") && e.Line.Contains("pedido "));
        Assert.Equal(span.TraceId, log.TraceId);
    }

    // ---- traces

    [Fact]
    public async Task The_request_span_is_a_child_of_the_http_span_and_has_provider_and_close_children()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(tenant.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10));
        var id = r.Header("x-orbita-request-id")!;

        var span = Assert.Single(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        Assert.Equal("Microsoft.AspNetCore", span.Parent?.Source.Name);
        Assert.Equal(span.TraceId, span.Parent!.TraceId);
        Assert.Equal((tenant.Id, "Dev", "orbita-economico", "ok"), (TelemetryCapture.Tag(span, "orbita.tenant_id"), TelemetryCapture.Tag(span, "orbita.frente"),
            TelemetryCapture.Tag(span, "orbita.alias_resolved"), TelemetryCapture.Tag(span, "orbita.status")));
        Assert.Single(t.Spans(a => a.OperationName == "orbita.provider_call" && a.ParentSpanId == span.SpanId));
        Assert.Equal("settle", TelemetryCapture.Tag(Assert.Single(t.Spans(a => a.OperationName == "orbita.close" && a.ParentSpanId == span.SpanId)), "orbita.outcome"));
    }

    [Fact]
    public async Task A_refused_request_has_an_error_span_with_the_code_and_no_provider_span()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        var basic = await tenant.AddUserAsync(premium: false);
        using var f = Priced();
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(f.Issuer.Token(basic, tenant.Id)).PostMessages(ApiHelpers.Message("orbita-premium"));
        var id = r.Header("x-orbita-request-id")!;

        var span = Assert.Single(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        Assert.Equal(System.Diagnostics.ActivityStatusCode.Error, span.Status);
        Assert.Equal("alias_not_allowed", TelemetryCapture.Tag(span, "orbita.error_code"));
        Assert.Empty(t.Spans(a => a.OperationName == "orbita.provider_call" && a.ParentSpanId == span.SpanId));
    }

    [Fact]
    public async Task A_provider_failure_records_only_the_canonical_code_in_the_span()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced(new() { ["Orbita:Resilience:MaxRetries"] = "0" });
        f.Simulated.FailWith = new CanonicalError(502, "provider_error", "mensagem-interna-do-provedor");
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(tenant.Token(f)).PostMessages(ApiHelpers.Message(maxTokens: 10));
        var id = r.Header("x-orbita-request-id")!;

        var span = Assert.Single(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        Assert.Equal("provider_error", TelemetryCapture.Tag(span, "orbita.error_code"));
        var all = t.Spans(a => a.TraceId == span.TraceId).SelectMany(a => a.TagObjects.Select(x => x.Value?.ToString()).Append(a.StatusDescription).Append(a.DisplayName));
        Assert.DoesNotContain(all, v => v?.Contains("mensagem-interna") == true);
        Assert.Equal("erro", Assert.Single(t.ForTenant(tenant.Id, "orbita.gateway.requests")).Tags["status"]);
    }

    // ---- sem conteúdo nem segredo

    [Fact]
    public async Task No_metric_span_or_log_carries_prompt_pii_secret_or_token()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();
        var cpf = AuditSamples.Cpf(21);
        const string email = "maria@example.com";
        const string key = "AKIAIOSFODNN7EXAMPLE";
        const string prompt = "texto-livre-do-prompt-xyz";
        var token = tenant.Token(f);

        var r = await f.ClientWith(token).PostMessages(ApiHelpers.Message(text: $"{prompt} CPF {cpf} {email} chave {key}", maxTokens: 10));
        Assert.Equal(200, r.Status);
        var id = r.Header("x-orbita-request-id")!;

        var span = Assert.Single(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        var values = t.ForTenant(tenant.Id).SelectMany(s => s.Tags.Values.Select(v => v?.ToString()))
            .Concat(t.Spans(a => a.TraceId == span.TraceId).SelectMany(a => a.TagObjects.Select(x => x.Value?.ToString())
                .Concat(a.Events.SelectMany(e => e.Tags.Select(x => x.Value?.ToString()))).Append(a.DisplayName).Append(a.StatusDescription)))
            .Concat(f.Logs.Lines)
            .Where(v => v is not null).ToList();

        foreach (var secret in new[] { cpf, email, key, prompt, token, "Bearer" })
            Assert.DoesNotContain(values, v => v!.Contains(secret));
        Assert.DoesNotContain(values, v => v!.Contains("x-api-key", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("orbita-auto", "orbita-auto")]
    [InlineData("orbita-economico", "orbita-economico")]
    [InlineData("CPF 111.444.777-35 maria@example.com segredo-no-model", "desconhecido")]
    public async Task The_model_field_never_reaches_the_span_or_the_log_unless_it_is_a_known_alias(string model, string expected)
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced();
        using var t = new TelemetryCapture();

        var r = await f.ClientWith(tenant.Token(f)).PostMessages(ApiHelpers.Message(model, maxTokens: 10));
        var id = r.Header("x-orbita-request-id")!;

        var span = Assert.Single(t.Spans(a => a.OperationName == "orbita.request" && TelemetryCapture.Tag(a, "orbita.request_id") == id));
        Assert.Equal(expected, TelemetryCapture.Tag(span, "orbita.alias_requested"));
        var all = t.Spans(a => a.TraceId == span.TraceId).SelectMany(a => a.TagObjects.Select(x => x.Value?.ToString())).Concat(f.Logs.Lines);
        Assert.DoesNotContain(all, v => v?.Contains("segredo-no-model") == true || v?.Contains("111.444.777-35") == true || v?.Contains("maria@example.com") == true);
    }

    // ---- exportação

    [Fact]
    public async Task An_unreachable_otlp_endpoint_does_not_change_requests_readiness_or_latency()
    {
        await using var tenant = await TempTenant.CreateAsync(100, 100);
        using var f = Priced(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:1" });
        var client = f.ClientWith(tenant.Token(f));
        await client.PostMessages(ApiHelpers.Message(maxTokens: 10)); // aquece o host

        var slowest = TimeSpan.Zero;
        for (var i = 0; i < 5; i++)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var r = await client.PostMessages(ApiHelpers.Message(maxTokens: 10));
            slowest = TimeSpan.FromTicks(Math.Max(slowest.Ticks, started.Elapsed.Ticks));
            Assert.Equal(200, r.Status);
        }
        var ready = await f.CreateClient().GetAsync("/health/ready");

        Assert.Equal(System.Net.HttpStatusCode.OK, ready.StatusCode);
        // A exportação é em lote e assíncrona: com o destino fora do ar o cliente não espera por ela (o timeout do exportador é de segundos).
        Assert.True(slowest < TimeSpan.FromSeconds(2), $"Pedido mais lento: {slowest.TotalMilliseconds:F0} ms");
    }
}
