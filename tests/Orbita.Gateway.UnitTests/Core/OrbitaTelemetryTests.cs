using System.Diagnostics;
using System.Diagnostics.Metrics;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Costing;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Telemetry;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.UnitTests.Core;

public sealed class OrbitaTelemetryTests : IDisposable
{
    private sealed record Sample(string Instrument, double Value, Dictionary<string, object?> Tags);

    // Os instrumentos são estáticos e globais: cada teste usa um Tenant exclusivo e só lê o que é dele.
    private readonly string _tenant = "t-" + Guid.NewGuid().ToString("N");
    private readonly List<Sample> _samples = [];
    private readonly List<Activity> _activities = [];
    private readonly MeterListener _meters = new();
    private readonly ActivityListener _spans;
    private readonly object _lock = new();

    public OrbitaTelemetryTests()
    {
        _meters.InstrumentPublished = (i, l) => { if (i.Meter.Name == OrbitaTelemetry.Name) l.EnableMeasurementEvents(i); };
        _meters.SetMeasurementEventCallback<long>((i, v, tags, _) => Add(i, v, tags));
        _meters.SetMeasurementEventCallback<double>((i, v, tags, _) => Add(i, v, tags));
        _meters.Start();
        _spans = new ActivityListener
        {
            ShouldListenTo = s => s.Name == OrbitaTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { lock (_lock) _activities.Add(a); },
        };
        ActivitySource.AddActivityListener(_spans);
    }

    public void Dispose() { _meters.Dispose(); _spans.Dispose(); }

    private void Add(Instrument i, double v, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var d = tags.ToArray().ToDictionary(t => t.Key, t => t.Value);
        lock (_lock) _samples.Add(new Sample(i.Name, v, d));
    }

    private List<Sample> Mine(string? instrument = null)
    {
        lock (_lock)
            return _samples.Where(s => (instrument is null || s.Instrument == instrument) && s.Tags.GetValueOrDefault("tenant_id") as string == _tenant).ToList();
    }

    private sealed class Outcome(CanonicalError? error, bool fillUsage, bool throwCancel = false) : IPipelineStep
    {
        public Task<CanonicalError?> ExecuteAsync(RequestContext c, CancellationToken ct)
        {
            if (throwCancel) throw new OperationCanceledException(ct);
            c.User = new UserInfo("ana", c.Caller.TenantId, "Ana", new TeamInfo(TeamId, "Eng", 10m), new PlanInfo(Guid.NewGuid(), "basico", 5m, ["orbita-economico"]));
            c.Route = new RouteDecision("orbita-economico", "padrao");
            if (fillUsage) { c.Usage = new TokenUsage(10, 20); c.Cost = 0.0123m; }
            return Task.FromResult(error);
        }
    }

    private static readonly Guid TeamId = Guid.Parse("c0000000-0000-4000-8000-000000000001");

    private sealed class FailingLedger : IBudgetLedger
    {
        public Task<ReserveResult> ReserveAsync(ReserveRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task SettleAsync(ReservationRef r, decimal c, AuditRecord a, CancellationToken ct) => throw new InvalidOperationException("banco fora");
        public Task ReleaseAsync(ReservationRef r, AuditRecord a, CancellationToken ct) => throw new InvalidOperationException("banco fora");
        public Task RecordAuditAsync(string t, AuditRecord a, CancellationToken ct) => throw new InvalidOperationException("banco fora");
        public Task<UsageSnapshot> GetUsageAsync(string t, string u, Guid team, decimal q, decimal c, CancellationToken ct) => throw new NotSupportedException();
    }

    private RequestContext Context(string? frente = "Office", string requestId = "req_1") =>
        new(requestId, new Caller(_tenant, "ana", frente), new MessageRequest { Model = "orbita-economico" });

    private Task<CanonicalError?> Run(CanonicalError? error, bool usage, string? frente = "Office", string requestId = "req_1") =>
        TestPipelines.Create([new Outcome(error, usage)], new UnusedLedger()).RunAsync(Context(frente, requestId));

    [Fact]
    public async Task An_ok_request_records_count_tokens_and_cost_with_tenant_team_and_front()
    {
        await Run(null, usage: true);

        var team = TeamId.ToString();
        var req = Assert.Single(Mine("orbita.gateway.requests"));
        Assert.Equal(("Office", team, "ok"), (req.Tags["frente"], req.Tags["team_id"], req.Tags["status"]));
        var tokens = Mine("orbita.gateway.tokens").ToDictionary(s => (string)s.Tags["direction"]!, s => s.Value);
        Assert.Equal((10, 20), (tokens["input"], tokens["output"]));
        var cost = Assert.Single(Mine("orbita.gateway.cost"));
        Assert.Equal(0.0123, cost.Value, 6);
        Assert.Equal(("Office", team), (cost.Tags["frente"], cost.Tags["team_id"]));
    }

    [Fact]
    public async Task A_request_without_front_uses_sem_frente()
    {
        await Run(null, usage: true, frente: null);
        Assert.All(Mine(), s => Assert.Equal("sem_frente", s.Tags["frente"]));
    }

    [Fact]
    public async Task A_request_refused_before_the_user_is_resolved_uses_sem_equipe()
    {
        var pipeline = TestPipelines.Create([new Reject(CanonicalError.UserNotProvisioned())], new UnusedLedger());
        await pipeline.RunAsync(Context());

        var req = Assert.Single(Mine("orbita.gateway.requests"));
        Assert.Equal(("sem_equipe", "bloqueado"), (req.Tags["team_id"], req.Tags["status"]));
    }

    private sealed class Reject(CanonicalError error) : IPipelineStep
    {
        public Task<CanonicalError?> ExecuteAsync(RequestContext c, CancellationToken ct) => Task.FromResult<CanonicalError?>(error);
    }

    [Fact]
    public async Task A_blocked_request_has_no_tokens_and_no_cost()
    {
        await Run(BudgetErrors.Exceeded(BudgetLimit.TeamCap), usage: false);

        Assert.Equal("bloqueado", Assert.Single(Mine("orbita.gateway.requests")).Tags["status"]);
        Assert.Empty(Mine("orbita.gateway.tokens"));
        Assert.Empty(Mine("orbita.gateway.cost"));
    }

    [Fact]
    public async Task A_provider_error_has_no_cost_even_with_usage_in_the_context()
    {
        await Run(CanonicalError.ProviderError(), usage: true);

        Assert.Equal("erro", Assert.Single(Mine("orbita.gateway.requests")).Tags["status"]);
        Assert.Empty(Mine("orbita.gateway.cost"));
    }

    [Fact]
    public async Task The_cost_is_recorded_even_when_the_audit_row_was_not_written()
    {
        var pipeline = TestPipelines.Create([new Outcome(null, true)], new FailingLedger());
        await pipeline.RunAsync(Context());

        Assert.Single(Mine("orbita.gateway.cost"));
        Assert.Equal("ok", Assert.Single(Mine("orbita.gateway.requests")).Tags["status"]);
    }

    [Fact]
    public async Task A_blocked_request_whose_audit_fails_is_counted_as_blocked_with_the_final_status()
    {
        // O fechamento troca o erro por audit_unavailable (503): a métrica usa o desfecho final, depois do fechamento.
        var pipeline = TestPipelines.Create([new Reject(CanonicalError.AliasNotAllowed("x"))], new FailingLedger());
        var error = await pipeline.RunAsync(Context());

        Assert.Equal("audit_unavailable", error!.Code);
        Assert.Single(Mine("orbita.gateway.requests"));
    }

    [Fact]
    public async Task Label_sets_are_fixed_user_id_only_on_cost_and_request_id_never()
    {
        await Run(null, usage: true, requestId: "req_unico_" + _tenant);

        var expected = new Dictionary<string, string[]>
        {
            ["orbita.gateway.requests"] = ["frente", "status", "team_id", "tenant_id"],
            ["orbita.gateway.request.duration"] = ["frente", "status", "team_id", "tenant_id"],
            ["orbita.gateway.tokens"] = ["direction", "frente", "team_id", "tenant_id"],
            ["orbita.gateway.cost"] = ["frente", "team_id", "tenant_id", "user_id"],
        };
        foreach (var (name, labels) in expected)
            Assert.All(Mine(name), s => Assert.Equal(labels, s.Tags.Keys.Order().ToArray()));
        Assert.All(Mine(), s => Assert.DoesNotContain(s.Tags.Values, v => v is string str && str.Contains("req_unico_")));
        Assert.All(Mine(), s => Assert.DoesNotContain("error_code", s.Tags.Keys));
    }

    [Fact]
    public async Task Two_requests_of_the_same_user_fall_in_the_same_series()
    {
        await Run(null, usage: true, requestId: "req_a");
        await Run(null, usage: true, requestId: "req_b");

        Assert.Single(Mine("orbita.gateway.requests").Select(s => string.Join('|', s.Tags.OrderBy(t => t.Key).Select(t => t.Value))).Distinct());
    }

    [Theory]
    [InlineData("ok", null)]
    [InlineData("erro", "provider_timeout")]
    [InlineData("bloqueado", "alias_not_allowed")]
    public async Task Duration_is_recorded_for_every_outcome(string status, string? code)
    {
        CanonicalError? error = code switch { "provider_timeout" => CanonicalError.ProviderTimeout(), "alias_not_allowed" => CanonicalError.AliasNotAllowed("x"), _ => null };
        await Run(error, usage: false);

        var d = Assert.Single(Mine("orbita.gateway.request.duration"));
        Assert.Equal(status, d.Tags["status"]);
        Assert.True(d.Value >= 0);
    }

    [Fact]
    public async Task A_cancelled_request_records_duration_with_status_erro()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var pipeline = TestPipelines.Create([new Outcome(null, false, throwCancel: true)], new UnusedLedger());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipeline.RunAsync(Context(), cts.Token));

        Assert.Equal("erro", Assert.Single(Mine("orbita.gateway.request.duration")).Tags["status"]);
    }

    [Fact]
    public async Task The_request_span_carries_metadata_and_a_close_child()
    {
        var id = "req_span_" + _tenant;
        await Run(null, usage: true, requestId: id);

        var request = Assert.Single(Spans("orbita.request", id));
        Assert.Equal(("ok", _tenant, "ana", "Office", "orbita-economico", "padrao"),
            ((string?)request.GetTagItem("orbita.status"), (string?)request.GetTagItem("orbita.tenant_id"), (string?)request.GetTagItem("orbita.user_id"),
             (string?)request.GetTagItem("orbita.frente"), (string?)request.GetTagItem("orbita.alias_resolved"), (string?)request.GetTagItem("orbita.route_reason")));
        Assert.Equal(TeamId.ToString(), request.GetTagItem("orbita.team_id"));
        var close = lockedSingle(a => a.OperationName == "orbita.close" && a.ParentId == request.Id);
        Assert.Equal("audit_only", close.GetTagItem("orbita.outcome"));
    }

    [Fact]
    public async Task A_refused_request_marks_the_span_as_error_with_only_the_code()
    {
        var id = "req_err_" + _tenant;
        var error = new CanonicalError(502, "provider_error", "mensagem secreta do provedor");
        await Run(error, usage: false, requestId: id);

        var request = Assert.Single(Spans("orbita.request", id));
        Assert.Equal(ActivityStatusCode.Error, request.Status);
        Assert.Equal("provider_error", request.StatusDescription);
        Assert.Equal("provider_error", request.GetTagItem("orbita.error_code"));
        Assert.DoesNotContain(request.TagObjects, t => t.Value?.ToString()?.Contains("secreta") == true);
        Assert.DoesNotContain(request.Events, _ => true);
        Assert.DoesNotContain(Snapshot().Where(a => a.RootId == request.RootId), a => a.StatusDescription?.Contains("secreta") == true);
    }

    [Theory]
    [InlineData("orbita-economico", "orbita-economico")]
    [InlineData(null, "desconhecido")]
    public async Task The_requested_alias_in_the_span_is_the_recognized_one_never_the_raw_model_text(string? recognized, string expected)
    {
        var id = "req_alias_" + _tenant;
        var context = new RequestContext(id, new Caller(_tenant, "ana", "Office"), new MessageRequest { Model = "texto livre com CPF 000.000.000-00" }) { RequestedAlias = recognized };

        await TestPipelines.Create([new Outcome(null, false)], new UnusedLedger()).RunAsync(context);

        var span = Assert.Single(Spans("orbita.request", id));
        Assert.Equal(expected, span.GetTagItem("orbita.alias_requested"));
        Assert.DoesNotContain(span.TagObjects, t => t.Value?.ToString()?.Contains("CPF") == true);
    }

    [Theory]
    [InlineData("2", true)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData(" 2", false)]
    [InlineData("+2", false)]
    [InlineData("99999999999999999999", false)]
    public void Only_an_integer_above_zero_counts_as_a_client_retry(string? header, bool expected)
    {
        var front = "F" + Guid.NewGuid().ToString("N");
        OrbitaTelemetry.RecordClientRetry(header, front);

        Sample[] mine;
        lock (_lock) mine = _samples.Where(s => s.Instrument == "orbita.gateway.client_retries" && (string?)s.Tags["frente"] == front).ToArray();
        Assert.Equal(expected ? 1 : 0, mine.Length);
        if (expected) Assert.Equal(["frente"], mine[0].Tags.Keys.ToArray());
    }

    [Fact]
    public void A_retry_without_front_is_counted_as_sem_frente()
    {
        OrbitaTelemetry.RecordClientRetry("1", null);

        lock (_lock) Assert.Contains(_samples, s => s.Instrument == "orbita.gateway.client_retries" && (string?)s.Tags["frente"] == "sem_frente");
    }

    [Fact]
    public void The_audit_contingency_counter_carries_only_the_tenant()
    {
        OrbitaTelemetry.RecordAuditContingency(_tenant);
        var s = Assert.Single(Mine("orbita.gateway.audit_contingency"));
        Assert.Equal(["tenant_id"], s.Tags.Keys.ToArray());
    }

    /// <summary>Cópia dos spans até agora. O listener é global ao processo e outros testes geram spans em paralelo: nunca enumerar a lista viva.</summary>
    private List<Activity> Snapshot()
    {
        lock (_lock) return [.. _activities];
    }

    private List<Activity> Spans(string name, string requestId)
    {
        lock (_lock) return _activities.Where(a => a.OperationName == name && (string?)a.GetTagItem("orbita.request_id") == requestId).ToList();
    }

    private Activity lockedSingle(Func<Activity, bool> predicate)
    {
        lock (_lock) return Assert.Single(_activities, a => predicate(a));
    }
}
