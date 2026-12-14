using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Providers;
using Orbita.Providers.Simulated;

namespace Orbita.Gateway.UnitTests.Core;

public class ResilientChatClientTests
{
    private static readonly List<ChatMessage> Messages = [new(ChatRole.User, "olá")];

    private static (ResilientChatClient Client, SimulatedOptions Simulated, FakeTimeProvider Time) Build(Action<ResilienceOptions>? change = null)
    {
        var simulated = new SimulatedOptions();
        var options = new ResilienceOptions();
        change?.Invoke(options);
        var time = new FakeTimeProvider();
        return (new ResilientChatClient(new SimulatedChatClient(simulated), options, time), simulated, time);
    }

    private static CanonicalErrorException Transient() => new(CanonicalError.ProviderError(retryable: true));

    /// <summary>Roda a chamada e avança o relógio falso até ela terminar (sem dormir de verdade).</summary>
    private static async Task<T> Drive<T>(Task<T> call, FakeTimeProvider time)
    {
        while (!call.IsCompleted)
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Yield();
        }
        return await call;
    }

    [Fact]
    public async Task Transient_failure_then_success_retries_once()
    {
        var (client, simulated, time) = Build();
        simulated.Enqueue(Transient());
        simulated.Enqueue(null);

        var response = await Drive(client.GetResponseAsync(Messages), time);

        Assert.NotNull(response);
        Assert.Equal(2, simulated.Calls);
    }

    [Fact]
    public async Task Persistent_transient_failure_stops_after_the_single_retry_with_the_provider_error()
    {
        var (client, simulated, time) = Build();
        simulated.Enqueue(Transient());
        simulated.Enqueue(Transient());

        var ex = await Assert.ThrowsAsync<CanonicalErrorException>(() => Drive(client.GetResponseAsync(Messages), time));

        Assert.Equal("provider_error", ex.Error.Code);
        Assert.Equal(2, simulated.Calls);
    }

    [Fact]
    public async Task Non_transient_error_is_not_retried()
    {
        var (client, simulated, _) = Build();
        simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderError()));

        await Assert.ThrowsAsync<CanonicalErrorException>(() => client.GetResponseAsync(Messages));

        Assert.Equal(1, simulated.Calls);
    }

    [Fact]
    public async Task Zero_retries_never_retries()
    {
        var (client, simulated, _) = Build(o => o.MaxRetries = 0);
        simulated.Enqueue(Transient());

        await Assert.ThrowsAsync<CanonicalErrorException>(() => client.GetResponseAsync(Messages));

        Assert.Equal(1, simulated.Calls);
    }

    [Fact]
    public async Task Provider_retry_after_is_respected_before_the_second_call()
    {
        var (client, simulated, time) = Build();
        simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited(retryAfterSeconds: 2)));
        simulated.Enqueue(null);

        var call = client.GetResponseAsync(Messages);
        await Task.Yield();
        time.Advance(TimeSpan.FromMilliseconds(1900));
        await Task.Yield();
        Assert.Equal(1, simulated.Calls);

        var response = await Drive(call, time);

        Assert.NotNull(response);
        Assert.Equal(2, simulated.Calls);
    }

    [Fact]
    public async Task Retry_after_above_the_cap_waits_only_the_cap()
    {
        var (client, simulated, time) = Build(o => o.RetryAfterCap = TimeSpan.FromSeconds(5));
        simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited(retryAfterSeconds: 60)));
        simulated.Enqueue(null);

        var call = client.GetResponseAsync(Messages);
        await Task.Yield();
        time.Advance(TimeSpan.FromSeconds(5.1));
        await Task.Yield();
        await Task.Delay(50);

        Assert.True(call.IsCompleted);
        Assert.Equal(2, simulated.Calls);
    }

    [Fact]
    public async Task Persistent_provider_rate_limit_surfaces_the_provider_wait()
    {
        var (client, simulated, time) = Build();
        simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited(3)));
        simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited(3)));

        var ex = await Assert.ThrowsAsync<CanonicalErrorException>(() => Drive(client.GetResponseAsync(Messages), time));

        Assert.Equal(("provider_rate_limited", 3), (ex.Error.Code, ex.Error.RetryAfterSeconds));
    }

    [Fact]
    public async Task Persistent_provider_429_without_retry_after_still_tells_the_client_how_long_to_wait()
    {
        var (client, simulated, time) = Build(o => o.RetryAfterCap = TimeSpan.FromSeconds(5));
        simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited()));
        simulated.Enqueue(new CanonicalErrorException(CanonicalError.ProviderRateLimited()));

        var ex = await Assert.ThrowsAsync<CanonicalErrorException>(() => Drive(client.GetResponseAsync(Messages), time));

        Assert.Equal(("provider_rate_limited", 5), (ex.Error.Code, ex.Error.RetryAfterSeconds));
    }

    [Fact]
    public async Task Timeout_becomes_provider_timeout_and_is_not_retried()
    {
        var (client, simulated, time) = Build(o => o.ProviderTimeout = TimeSpan.FromMilliseconds(200));
        simulated.Delay = TimeSpan.FromSeconds(10);

        var call = client.GetResponseAsync(Messages);
        await Task.Yield();
        time.Advance(TimeSpan.FromMilliseconds(250));
        var ex = await Assert.ThrowsAsync<CanonicalErrorException>(() => call);

        Assert.Equal("provider_timeout", ex.Error.Code);
        Assert.Equal(1, simulated.Calls);
    }

    [Fact]
    public async Task Client_cancellation_is_not_a_timeout()
    {
        var (client, simulated, _) = Build();
        simulated.Delay = TimeSpan.FromSeconds(10);
        using var cts = new CancellationTokenSource();

        var call = client.GetResponseAsync(Messages, null, cts.Token);
        await Task.Yield();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }
}

public class SimulatedScriptTests
{
    [Fact]
    public async Task Script_is_consumed_one_outcome_per_call_then_normal_behaviour_returns()
    {
        var options = new SimulatedOptions();
        options.Enqueue(new CanonicalErrorException(CanonicalError.ProviderError(true)));
        options.Enqueue(null);
        var client = new SimulatedChatClient(options);
        List<ChatMessage> messages = [new(ChatRole.User, "x")];

        await Assert.ThrowsAsync<CanonicalErrorException>(() => client.GetResponseAsync(messages));
        var second = await client.GetResponseAsync(messages);
        var third = await client.GetResponseAsync(messages);

        Assert.Equal(second.Text, third.Text);
        Assert.Equal(3, options.Calls);
    }

    [Fact]
    public async Task Fail_with_still_applies_when_there_is_no_script()
    {
        var options = new SimulatedOptions { FailWith = CanonicalError.ProviderTimeout() };
        var client = new SimulatedChatClient(options);

        var ex = await Assert.ThrowsAsync<CanonicalErrorException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "x")]));

        Assert.Equal("provider_timeout", ex.Error.Code);
    }
}
