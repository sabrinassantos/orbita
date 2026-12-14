using Anthropic.Exceptions;
using Microsoft.Extensions.Time.Testing;
using Orbita.Gateway.Api;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>O erro do Gateway chega ao SDK como exceção tipada, com o código estável e o request_id legíveis.</summary>
public class SdkErrorsTests
{
    private static void AssertError(AnthropicServiceException ex, string code)
    {
        Assert.Equal(code, SdkErrors.CodeOf(ex));
        Assert.False(string.IsNullOrWhiteSpace(SdkErrors.RequestIdOf(ex)));
    }

    [Fact]
    public async Task Unknown_alias_is_a_400_with_unknown_model()
    {
        using var f = new GatewayFactory();
        var ex = await Assert.ThrowsAsync<AnthropicBadRequestException>(
            () => f.AsAna().Messages.Create(SdkRequests.Text("claude-haiku-5-5")));
        AssertError(ex, "unknown_model");
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task Alias_outside_the_plan_is_a_403_with_alias_not_allowed()
    {
        using var f = new GatewayFactory();
        var ex = await Assert.ThrowsAsync<AnthropicForbiddenException>(
            () => f.AsAna().Messages.Create(SdkRequests.Text("orbita-premium")));
        AssertError(ex, "alias_not_allowed");
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task Exhausted_budget_is_a_429_with_budget_exceeded_and_one_attempt()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10, quota: 1000);
        using var f = new GatewayFactory(extraConfig: BudgetConfig.OneUsdPerOutputToken(), timeProvider: new FakeTimeProvider(BudgetConfig.Now));
        await t.SeedSpentAsync(t.Sub(), 10, BudgetConfig.Now);

        var ex = await Assert.ThrowsAsync<AnthropicRateLimitException>(
            () => f.WithApiKey(t.Token(f)).Messages.Create(SdkRequests.Text()));

        AssertError(ex, "budget_exceeded");
        Assert.Equal(0, f.Simulated.Calls);
        // O Gateway recebeu e auditou um pedido só (sem retry), e o bloqueio não deixou Reserva.
        Assert.Equal(1, await TempTenant.Scalar<long>(t.Id, $"SELECT count(*) FROM audit_log WHERE tenant_id = '{t.Id}'"));
        Assert.Equal(1, await t.CountAsync()); // só a linha do seed
    }

    [Fact]
    public async Task Provider_timeout_is_a_504_with_provider_timeout()
    {
        using var f = new GatewayFactory();
        f.Simulated.FailWith = CanonicalError.ProviderTimeout();
        var ex = await Assert.ThrowsAsync<AnthropicGatewayTimeoutException>(
            () => f.AsAna().Messages.Create(SdkRequests.Text()));
        AssertError(ex, "provider_timeout");
        Assert.Equal(504, (int)ex.StatusCode);
    }

    [Fact]
    public async Task Image_block_is_a_400_with_unsupported_content()
    {
        using var f = new GatewayFactory();
        var ex = await Assert.ThrowsAsync<AnthropicBadRequestException>(
            () => f.AsAna().Messages.Create(SdkRequests.WithImage()));
        AssertError(ex, "unsupported_content");
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task CreateStreaming_is_refused_with_a_readable_400()
    {
        using var f = new GatewayFactory();
        var sdk = f.AsAna();

        var ex = await Assert.ThrowsAsync<AnthropicBadRequestException>(async () =>
        {
            await foreach (var _ in sdk.Messages.CreateStreaming(SdkRequests.Text())) { }
        });

        AssertError(ex, "streaming_not_supported");
        Assert.Equal(0, f.Simulated.Calls);
    }

    [Fact]
    public async Task The_request_id_header_of_an_error_matches_the_one_in_the_body()
    {
        using var f = new GatewayFactory();
        var spy = new HttpSpy();

        var ex = await Assert.ThrowsAsync<AnthropicForbiddenException>(
            () => f.AsAna(spy: spy).Messages.Create(SdkRequests.Text("orbita-premium")));

        Assert.Equal(SdkErrors.RequestIdOf(ex), spy.ResponseHeaders[RequestIdMiddleware.HeaderName]);
        Assert.Equal("alias_not_allowed", spy.ResponseHeaders["x-orbita-error-code"]);
    }

    [Theory]
    [InlineData("orbita-premium", "alias_not_allowed")] // 403
    [InlineData("claude-haiku-5-5", "unknown_model")] // 400
    public async Task Client_errors_are_not_retried_by_the_default_sdk_retry(string model, string code)
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 100, quota: 100);
        using var f = new GatewayFactory();
        await TempTenant.Exec(t.Id, $"UPDATE plans SET allowed_aliases = ARRAY['orbita-economico'] WHERE id = '{t.PremiumPlan}'");
        var sdk = f.WithApiKey(t.Token(f), maxRetries: 2);

        var ex = await Assert.ThrowsAnyAsync<AnthropicServiceException>(() => sdk.Messages.Create(SdkRequests.Text(model)));

        Assert.Equal(code, SdkErrors.CodeOf(ex));
        Assert.Equal(1, await TempTenant.Scalar<long>(t.Id, $"SELECT count(*) FROM audit_log WHERE tenant_id = '{t.Id}'")); // uma linha: o SDK não repetiu
    }
}
