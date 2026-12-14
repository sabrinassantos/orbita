using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Masking;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.UnitTests.Core;

public class AuditTests
{
    // ---- 3.1: mapeamento de status e política, um por código canônico

    public static TheoryData<CanonicalError?, string, AuditFailurePolicy> Outcomes => new()
    {
        { null, "ok", AuditFailurePolicy.RetryThenOriginal },
        { CanonicalError.InvalidRequest("x"), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.UnknownModel("x"), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.StreamingNotSupported(), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.UnsupportedContent(), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.ContextTooLarge(2, 1), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.AliasNotAllowed("x"), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.UserNotProvisioned(), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.BudgetExceeded(BudgetLimit.Quota), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.RateLimited(1), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.ConcurrencyLimitExceeded(), "bloqueado", AuditFailurePolicy.FailClosed },
        { CanonicalError.ProviderError(), "erro", AuditFailurePolicy.RetryThenOriginal },
        { CanonicalError.ProviderTimeout(), "erro", AuditFailurePolicy.RetryThenOriginal },
        { CanonicalError.ProviderRateLimited(1), "erro", AuditFailurePolicy.RetryThenOriginal },
        { CanonicalError.ClientCancelled(), "erro", AuditFailurePolicy.RetryThenOriginal },
        { CanonicalError.Internal(), "erro", AuditFailurePolicy.RetryThenOriginal },
    };

    [Theory]
    [MemberData(nameof(Outcomes))]
    public void Status_and_failure_policy_follow_the_outcome(CanonicalError? error, string status, AuditFailurePolicy policy)
    {
        Assert.Equal(status, AuditOutcome.Status(error));
        Assert.Equal(policy, AuditOutcome.Policy(error));
    }

    [Fact]
    public void The_audit_unavailable_error_is_a_503_with_a_stable_code_and_no_internal_detail()
    {
        var error = CanonicalError.AuditUnavailable();
        Assert.Equal((503, "audit_unavailable"), (error.Status, error.Code));
        Assert.DoesNotContain("banco", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_record_has_no_field_that_can_carry_free_text_except_the_stable_codes()
    {
        // Só tipos de metadado: texto livre só existe nos campos de código estável (alias, motivo, error_code, ...).
        var names = typeof(AuditRecord).GetProperties().Select(p => p.Name).ToHashSet();
        Assert.DoesNotContain(names, n => n is "Prompt" or "Response" or "Content" or "Message" or "Text" or "Body");
    }

    // ---- fábrica da linha

    private static RequestContext Context()
    {
        var team = new TeamInfo(Guid.NewGuid(), "T", 50m);
        var plan = new PlanInfo(Guid.NewGuid(), "basico", 5m, ["orbita-economico"]);
        var context = new RequestContext("req_1", new Caller("vertice", "sub-1", "Office"), new MessageRequest { Messages = [new ChatMessage(ChatRole.User, "oi")] })
        {
            User = new UserInfo("sub-1", "vertice", "Ana", team, plan),
            Model = new ModelDefinition("orbita-economico", "simulated", "m", 1m, 5m, 200_000, null, false),
            Route = new Orbita.Gateway.Core.Routing.RouteDecision("orbita-economico", "padrao"),
            Usage = new Orbita.Gateway.Core.Costing.TokenUsage(120, 40),
            Cost = 0.002m,
            Masking = new MaskSession(),
        };
        context.Masking.Tokenize(MaskTypes.Cpf, "x");
        return context;
    }

    [Fact]
    public void The_factory_fills_the_record_from_the_context()
    {
        var context = Context();
        var at = new DateTimeOffset(2026, 12, 14, 1, 2, 3, TimeSpan.Zero);
        context.ReceivedAt = at;

        var record = context.ToAuditRecord(null, DateTimeOffset.MinValue);

        Assert.Equal(("vertice", "req_1", at, "sub-1", "Office"), (record.TenantId, record.RequestId, record.Timestamp, record.UserId, record.Frente));
        Assert.Equal(("orbita-economico", "simulated", "m", "padrao"), (record.Alias, record.Provider, record.UpstreamModel, record.RouteReason));
        Assert.Equal((120, 40, 0.002m, "ok", null), (record.TokensIn, record.TokensOut, record.CostUsd, record.Status, record.ErrorCode));
        Assert.Equal(1, record.MaskedCounts[MaskTypes.Cpf]);
    }

    [Fact]
    public void An_error_row_carries_the_code_and_no_cost()
    {
        var record = Context().ToAuditRecord(CanonicalError.ProviderTimeout(), DateTimeOffset.UnixEpoch);
        Assert.Equal(("erro", "provider_timeout", null), (record.Status, record.ErrorCode, record.CostUsd));
    }

    // ---- 5.1/5.3: política de falha no pipeline

    private sealed class Ledger : IBudgetLedger
    {
        public int WriteFailures { get; set; }
        public int Attempts { get; private set; }
        public List<AuditRecord> Rows { get; } = [];

        private Task Write(AuditRecord audit)
        {
            Attempts++;
            if (WriteFailures > 0) { WriteFailures--; throw new InvalidOperationException("banco fora"); }
            Rows.Add(audit);
            return Task.CompletedTask;
        }

        public Task<ReserveResult> ReserveAsync(ReserveRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task SettleAsync(ReservationRef r, decimal cost, AuditRecord audit, CancellationToken ct) => Write(audit);
        public Task ReleaseAsync(ReservationRef r, AuditRecord audit, CancellationToken ct) => Write(audit);
        public Task RecordAuditAsync(string tenantId, AuditRecord audit, CancellationToken ct) => Write(audit);
        public Task<UsageSnapshot> GetUsageAsync(string t, string u, Guid team, decimal q, decimal c, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Reporter : IAuditContingencyReporter
    {
        public List<AuditRecord> Reported { get; } = [];
        public void Report(AuditRecord record, Exception failure) => Reported.Add(record);
    }

    private sealed class Outcome(CanonicalError? error) : IPipelineStep
    {
        public Task<CanonicalError?> ExecuteAsync(RequestContext c, CancellationToken ct) => Task.FromResult(error);
    }

    private static MessagePipeline Pipeline(Ledger ledger, CanonicalError? outcome, Reporter reporter) =>
        TestPipelines.Create([new Outcome(outcome)], ledger, reporter);

    [Fact]
    public async Task A_blocked_request_fails_closed_after_a_single_attempt()
    {
        var ledger = new Ledger { WriteFailures = 5 };
        var reporter = new Reporter();

        var error = await Pipeline(ledger, CanonicalError.AliasNotAllowed("x"), reporter).RunAsync(Context());

        Assert.Equal("audit_unavailable", error!.Code);
        Assert.Equal(1, ledger.Attempts);
        Assert.Empty(reporter.Reported);
    }

    [Fact]
    public async Task A_served_request_retries_once_and_then_succeeds()
    {
        var ledger = new Ledger { WriteFailures = 1 };
        var reporter = new Reporter();

        var error = await Pipeline(ledger, null, reporter).RunAsync(Context());

        Assert.Null(error);
        Assert.Equal(2, ledger.Attempts);
        Assert.Single(ledger.Rows);
        Assert.Empty(reporter.Reported);
    }

    [Fact]
    public async Task A_served_request_that_keeps_failing_still_returns_the_response_and_reports_the_contingency()
    {
        var ledger = new Ledger { WriteFailures = 5 };
        var reporter = new Reporter();
        var context = Context();

        var error = await Pipeline(ledger, null, reporter).RunAsync(context);

        Assert.Null(error);
        Assert.Equal(2, ledger.Attempts);
        Assert.Empty(ledger.Rows);
        Assert.True(context.AuditNotRecorded);
        Assert.Equal("req_1", Assert.Single(reporter.Reported).RequestId);
    }

    [Theory]
    [InlineData("provider_error")]
    [InlineData("provider_timeout")]
    [InlineData("provider_rate_limited")]
    public async Task A_provider_failure_that_keeps_failing_returns_the_original_error_never_503(string code)
    {
        var original = code switch
        {
            "provider_error" => CanonicalError.ProviderError(),
            "provider_timeout" => CanonicalError.ProviderTimeout(),
            _ => CanonicalError.ProviderRateLimited(1),
        };
        var ledger = new Ledger { WriteFailures = 5 };
        var reporter = new Reporter();

        var error = await Pipeline(ledger, original, reporter).RunAsync(Context());

        Assert.Equal(code, error!.Code);
        Assert.Equal(2, ledger.Attempts);
        Assert.Equal(code, Assert.Single(reporter.Reported).ErrorCode);
    }

    [Fact]
    public async Task The_malformed_body_path_uses_the_same_rule()
    {
        var ledger = new Ledger { WriteFailures = 5 };
        var pipeline = Pipeline(ledger, null, new Reporter());

        var error = await pipeline.CloseFailedAsync(Context(), CanonicalError.InvalidRequest("x"));

        Assert.Equal("audit_unavailable", error.Code);
        Assert.Equal(1, ledger.Attempts);
    }

    [Fact]
    public void A_negative_retry_delay_is_invalid_and_names_the_option()
    {
        var errors = new AuditOptions { RetryDelay = TimeSpan.FromMilliseconds(-1) }.Validate();
        Assert.Contains("Orbita:Audit:RetryDelay", Assert.Single(errors));
        Assert.Empty(new AuditOptions().Validate());
    }
}
