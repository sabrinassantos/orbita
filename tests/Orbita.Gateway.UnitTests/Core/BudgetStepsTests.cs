using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Features;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.UnitTests.Core;

public class BudgetStepsTests
{
    private sealed class FakeLedger : IBudgetLedger
    {
        public ReserveResult Result { get; set; } = new ReserveResult.Accepted(new ReservationRef("vertice", Guid.NewGuid()), null);
        public ReserveRequest? Reserved { get; private set; }
        public List<decimal> Settled { get; } = [];
        public int Released { get; private set; }
        public int SettleFailures { get; set; }
        public bool ReleaseThrows { get; set; }

        public Task<ReserveResult> ReserveAsync(ReserveRequest request, CancellationToken ct) { Reserved = request; return Task.FromResult(Result); }
        public Task SettleAsync(ReservationRef r, decimal cost, CancellationToken ct)
        {
            if (SettleFailures-- > 0) throw new InvalidOperationException("banco fora");
            Settled.Add(cost);
            return Task.CompletedTask;
        }
        public Task ReleaseAsync(ReservationRef r, CancellationToken ct)
        {
            if (ReleaseThrows) throw new InvalidOperationException("banco fora");
            Released++;
            return Task.CompletedTask;
        }
        public Task<UsageSnapshot> GetUsageAsync(string t, string u, Guid team, decimal q, decimal c, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Flags(bool blocking) : IFeatureFlags
    {
        public ValueTask<bool> IsEnabledAsync(Feature feature, CancellationToken ct = default) => ValueTask.FromResult(feature == Feature.BudgetBlocking && blocking);
    }

    private sealed class Boom : IPipelineStep
    {
        public Task<CanonicalError?> ExecuteAsync(RequestContext c, CancellationToken ct) => throw new InvalidOperationException("inesperado");
    }

    private sealed class Fail(CanonicalError error) : IPipelineStep
    {
        public Task<CanonicalError?> ExecuteAsync(RequestContext c, CancellationToken ct) => Task.FromResult<CanonicalError?>(error);
    }

    private static RequestContext Context()
    {
        var team = new TeamInfo(Guid.NewGuid(), "T", 50m);
        var plan = new PlanInfo(Guid.NewGuid(), "basico", 5m, ["orbita-economico"]);
        var request = new MessageRequest { Messages = [new ChatMessage(ChatRole.User, "oi")], Options = new ChatOptions { MaxOutputTokens = 500 } };
        return new RequestContext("req_1", new Caller("vertice", "sub-1", null), request)
        {
            User = new UserInfo("sub-1", "vertice", "Ana", team, plan),
            Model = new ModelDefinition("orbita-economico", "simulated", "m", 1m, 5m, 200_000, null, false),
            EstimatedInputTokens = 1000,
        };
    }

    private static LimitAndReserveStep Step(FakeLedger ledger, bool blocking = true) =>
        new(ledger, new Flags(blocking), new BudgetOptions(), new LimitsOptions());

    [Fact]
    public async Task Reserve_asks_the_ledger_for_the_amount_from_the_catalog_prices_with_the_flag_resolved()
    {
        var ledger = new FakeLedger();
        var context = Context();

        var error = await Step(ledger, blocking: false).ExecuteAsync(context, default);

        Assert.Null(error);
        Assert.Equal(0.0035m, ledger.Reserved!.Amount);
        Assert.False(ledger.Reserved.Blocking);
        Assert.Equal(5m, ledger.Reserved.QuotaLimit);
        Assert.Equal(50m, ledger.Reserved.TeamCap);
        Assert.Equal(ledger.Reserved.TeamId, context.User!.Team.Id);
        Assert.NotNull(context.Reservation);
        Assert.Equal(0.0035m, context.ReservedUsd);
    }

    [Fact]
    public async Task Denied_reserve_returns_the_ledger_error_and_leaves_no_reservation()
    {
        var ledger = new FakeLedger { Result = new ReserveResult.Denied(CanonicalError.BudgetExceeded(BudgetLimit.TeamCap)) };
        var context = Context();

        var error = await Step(ledger).ExecuteAsync(context, default);

        Assert.Equal(("budget_exceeded", "team_cap"), (error!.Code, error.Limit));
        Assert.Null(context.Reservation);
    }

    [Fact]
    public async Task Warning_from_the_ledger_reaches_the_context()
    {
        var ledger = new FakeLedger { Result = new ReserveResult.Accepted(new ReservationRef("vertice", Guid.NewGuid()), new BudgetWarning(BudgetLimit.Quota, 85)) };
        var context = Context();

        await Step(ledger).ExecuteAsync(context, default);

        Assert.Equal("quota=85", context.BudgetWarning!.HeaderValue);
    }

    [Fact]
    public async Task Settle_uses_the_core_cost_and_closes_the_reservation()
    {
        var ledger = new FakeLedger();
        var context = Context();
        context.Reservation = new ReservationRef("vertice", Guid.NewGuid());
        context.Cost = 0.001m;

        await new SettleStep(ledger).ExecuteAsync(context, default);

        Assert.Equal([0.001m], ledger.Settled);
        Assert.True(context.ReservationClosed);
    }

    [Fact]
    public async Task Settle_retries_once_and_the_response_is_still_delivered_if_it_keeps_failing()
    {
        var ledger = new FakeLedger { SettleFailures = 5 };
        var context = Context();
        context.Reservation = new ReservationRef("vertice", Guid.NewGuid());
        context.Cost = 0.001m;

        var error = await new SettleStep(ledger).ExecuteAsync(context, default);

        Assert.Null(error);
        Assert.True(context.SettleFailed);
        Assert.Empty(ledger.Settled);
    }

    [Fact]
    public async Task Settle_succeeds_on_the_second_attempt()
    {
        var ledger = new FakeLedger { SettleFailures = 1 };
        var context = Context();
        context.Reservation = new ReservationRef("vertice", Guid.NewGuid());
        context.Cost = 0.002m;

        await new SettleStep(ledger).ExecuteAsync(context, default);

        Assert.Equal([0.002m], ledger.Settled);
        Assert.False(context.SettleFailed);
    }

    [Fact]
    public async Task Pipeline_releases_an_open_reservation_when_a_later_step_fails()
    {
        var ledger = new FakeLedger();
        var pipeline = new MessagePipeline([Step(ledger), new Fail(CanonicalError.ProviderTimeout())], ledger);
        var context = Context();

        var error = await pipeline.RunAsync(context);

        Assert.Equal("provider_timeout", error!.Code);
        Assert.Equal(1, ledger.Released);
    }

    [Fact]
    public async Task Pipeline_releases_when_a_step_throws_and_rethrows()
    {
        var ledger = new FakeLedger();
        var pipeline = new MessagePipeline([Step(ledger), new Boom()], ledger);

        await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.RunAsync(Context()));

        Assert.Equal(1, ledger.Released);
    }

    [Fact]
    public async Task Pipeline_releases_on_client_cancellation_even_though_the_token_is_cancelled()
    {
        var ledger = new FakeLedger();
        using var cts = new CancellationTokenSource();
        var cancelling = new CancelStep(cts);
        var pipeline = new MessagePipeline([Step(ledger), cancelling], ledger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipeline.RunAsync(Context(), cts.Token));

        Assert.Equal(1, ledger.Released);
    }

    private sealed class CancelStep(CancellationTokenSource cts) : IPipelineStep
    {
        public Task<CanonicalError?> ExecuteAsync(RequestContext c, CancellationToken ct)
        {
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult<CanonicalError?>(null);
        }
    }

    [Fact]
    public async Task Pipeline_does_not_release_a_settled_reservation()
    {
        var ledger = new FakeLedger();
        var context = Context();
        context.Cost = 0.001m;
        var pipeline = new MessagePipeline([Step(ledger), new SettleStep(ledger)], ledger);

        await pipeline.RunAsync(context);

        Assert.Equal(0, ledger.Released);
        Assert.Single(ledger.Settled);
    }

    [Fact]
    public async Task Pipeline_swallows_a_failed_release_because_the_reservation_expires_on_its_own()
    {
        var ledger = new FakeLedger { ReleaseThrows = true };
        var pipeline = new MessagePipeline([Step(ledger), new Fail(CanonicalError.ProviderError())], ledger);

        var error = await pipeline.RunAsync(Context());

        Assert.Equal("provider_error", error!.Code);
    }

    [Fact]
    public async Task Pipeline_without_reservation_never_touches_the_ledger()
    {
        var ledger = new FakeLedger();
        var pipeline = new MessagePipeline([new Fail(CanonicalError.UnknownModel("x"))], ledger);

        await pipeline.RunAsync(Context());

        Assert.Null(ledger.Reserved);
        Assert.Equal(0, ledger.Released);
    }

    [Fact]
    public void Cache_tokens_are_charged_at_the_input_price()
    {
        var model = new ModelDefinition("a", "p", "m", 10m, 20m, 1, null, false);

        var cost = Orbita.Gateway.Core.Costing.CostCalculator.Cost(model, new Orbita.Gateway.Core.Costing.TokenUsage(100, 50, CacheTokens: 400));

        Assert.Equal(500 * 10m / 1_000_000m + 50 * 20m / 1_000_000m, cost);
    }

    [Fact]
    public void Usage_normalizer_reads_cache_counters_from_the_provider()
    {
        var usage = new UsageDetails
        {
            InputTokenCount = 10, OutputTokenCount = 5,
            AdditionalCounts = new() { ["cache_read_input_tokens"] = 7, ["cache_creation_input_tokens"] = 3 },
        };

        Assert.Equal(new Orbita.Gateway.Core.Costing.TokenUsage(10, 5, 10), UsageNormalizer.Normalize(usage));
    }
}
