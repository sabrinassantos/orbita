using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;

namespace Orbita.Gateway.UnitTests.Core;

public class BudgetPolicyTests
{
    private static readonly BudgetOptions Options = new();

    private static LimitUsage Usage(decimal committed, decimal limit) => new(committed, 0, limit);

    [Fact]
    public void Reservation_amount_follows_the_catalog_prices_and_max_tokens()
    {
        var model = new ModelDefinition("orbita-economico", "simulated", "m", 1m, 5m, 200_000, null, false);

        Assert.Equal(0.0035m, ReservationCalculator.Amount(model, 1000, 500));
    }

    [Fact]
    public void Reservation_amount_is_zero_with_zero_prices()
    {
        var model = new ModelDefinition("a", "simulated", "m", 0m, 0m, 1, null, true);

        Assert.Equal(0m, ReservationCalculator.Amount(model, 5000, 5000));
    }

    [Fact]
    public void Below_warning_has_no_warning_and_is_not_blocked()
    {
        var result = BudgetPolicy.Evaluate(Usage(0, 100), Usage(0, 100), 79m, Options, blocking: true);

        Assert.Null(result.BlockedBy);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Quota_at_85_percent_warns_with_quota()
    {
        var result = BudgetPolicy.Evaluate(Usage(0, 100), Usage(0, 1000), 85m, Options, blocking: true);

        Assert.Equal("quota=85", result.Warning!.HeaderValue);
    }

    [Fact]
    public void The_closest_limit_wins_the_warning()
    {
        var result = BudgetPolicy.Evaluate(Usage(70, 100), Usage(85, 100), 12m, Options, blocking: true);

        Assert.Equal("team_cap=97", result.Warning!.HeaderValue);
    }

    [Fact]
    public void Tie_names_the_team_cap()
    {
        var result = BudgetPolicy.Evaluate(Usage(0, 100), Usage(0, 100), 90m, Options, blocking: true);

        Assert.Equal(BudgetLimit.TeamCap, result.Warning!.Limit);
    }

    [Fact]
    public void Exactly_one_hundred_percent_fits_with_a_warning()
    {
        var result = BudgetPolicy.Evaluate(Usage(90, 100), Usage(0, 1000), 10m, Options, blocking: true);

        Assert.Null(result.BlockedBy);
        Assert.Equal("quota=100", result.Warning!.HeaderValue);
    }

    [Fact]
    public void Above_one_hundred_percent_blocks_naming_the_exceeded_limit()
    {
        var quotaOnly = BudgetPolicy.Evaluate(Usage(0, 5), Usage(0, 1000), 6m, Options, blocking: true);
        var teamOnly = BudgetPolicy.Evaluate(Usage(0, 1000), Usage(0, 5), 6m, Options, blocking: true);
        var both = BudgetPolicy.Evaluate(Usage(0, 5), Usage(0, 5), 6m, Options, blocking: true);

        Assert.Equal(BudgetLimit.Quota, quotaOnly.BlockedBy);
        Assert.Equal(BudgetLimit.TeamCap, teamOnly.BlockedBy);
        Assert.Equal(BudgetLimit.TeamCap, both.BlockedBy);
    }

    [Fact]
    public void Reserved_amounts_count_towards_the_limit()
    {
        var quota = new LimitUsage(0, 8, 10);

        var result = BudgetPolicy.Evaluate(quota, Usage(0, 1000), 3m, Options, blocking: true);

        Assert.Equal(BudgetLimit.Quota, result.BlockedBy);
    }

    [Fact]
    public void Blocking_off_turns_the_block_into_a_warning_above_one_hundred()
    {
        var result = BudgetPolicy.Evaluate(Usage(0, 1000), Usage(50, 50), 5m, Options, blocking: false);

        Assert.Null(result.BlockedBy);
        Assert.Equal("team_cap=110", result.Warning!.HeaderValue);
    }

    [Fact]
    public void Warning_percent_comes_from_configuration()
    {
        var options = new BudgetOptions { WarnPercent = 50 };

        var result = BudgetPolicy.Evaluate(Usage(0, 100), Usage(0, 1000), 50m, options, blocking: true);

        Assert.Equal("quota=50", result.Warning!.HeaderValue);
    }

    [Fact]
    public void Percent_is_the_floor_of_committed_over_limit()
    {
        Assert.Equal(33, new LimitUsage(1, 0, 3).Percent);
        Assert.Equal(0, new LimitUsage(1, 0, 0).Percent);
    }

    [Fact]
    public void Budget_period_is_the_utc_month()
    {
        var now = new DateTimeOffset(2026, 12, 31, 23, 59, 58, TimeSpan.Zero);

        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), BudgetPeriod.Start(now));
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), BudgetPeriod.End(now));
    }
}

public class BudgetConfigurationValidatorTests
{
    private static IReadOnlyList<string> Validate(Action<BudgetOptions, LimitsOptions, ResilienceOptions>? change = null)
    {
        var (b, l, r) = (new BudgetOptions(), new LimitsOptions(), new ResilienceOptions());
        change?.Invoke(b, l, r);
        return BudgetConfigurationValidator.Validate(b, l, r);
    }

    [Fact]
    public void Defaults_are_valid() => Assert.Empty(Validate());

    [Fact]
    public void Reservation_shorter_than_the_provider_call_names_both_options()
    {
        var errors = Validate((b, _, r) => { b.ReservationTtl = TimeSpan.FromSeconds(30); r.ProviderTimeout = TimeSpan.FromSeconds(60); });

        var error = Assert.Single(errors);
        Assert.Contains("ReservationTtl", error);
        Assert.Contains("ProviderTimeout", error);
    }

    [Fact]
    public void Ttl_must_cover_the_retry_too()
    {
        var errors = Validate((b, _, r) =>
        {
            r.ProviderTimeout = TimeSpan.FromSeconds(100);
            r.MaxRetries = 1;
            b.ReservationTtl = TimeSpan.FromSeconds(150); // cobre um timeout, não dois
        });

        Assert.Contains(errors, e => e.Contains("ReservationTtl"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public void Retries_must_be_zero_or_one(int retries) =>
        Assert.Contains(Validate((_, _, r) => r.MaxRetries = retries), e => e.Contains("MaxRetries"));

    [Fact]
    public void Non_positive_timeout_and_negative_cap_are_invalid()
    {
        var errors = Validate((_, _, r) => { r.ProviderTimeout = TimeSpan.Zero; r.RetryAfterCap = TimeSpan.FromSeconds(-1); });

        Assert.Contains(errors, e => e.Contains("ProviderTimeout"));
        Assert.Contains(errors, e => e.Contains("RetryAfterCap"));
    }

    [Fact]
    public void Warn_percent_must_be_below_block_percent() =>
        Assert.Contains(Validate((b, _, _) => b.WarnPercent = 100), e => e.Contains("WarnPercent"));

    [Theory]
    [InlineData(0, 5)]
    [InlineData(30, 0)]
    public void Throttle_limits_must_be_at_least_one(int perWindow, int concurrent)
    {
        var errors = Validate((_, l, _) => { l.RequestsPerWindow = perWindow; l.MaxConcurrent = concurrent; });

        Assert.Contains(errors, e => e.Contains(perWindow == 0 ? "RequestsPerWindow" : "MaxConcurrent"));
    }
}
