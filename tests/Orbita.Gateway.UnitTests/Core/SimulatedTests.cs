using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Errors;
using Orbita.Providers.Simulated;

namespace Orbita.Gateway.UnitTests.Core;

public class SimulatedTests
{
    private static readonly ChatMessage[] Input = [new(ChatRole.User, "um dois três")];

    [Fact]
    public async Task Same_input_gives_same_output_and_usage()
    {
        var client = new SimulatedChatClient(new SimulatedOptions());

        var a = await client.GetResponseAsync(Input);
        var b = await client.GetResponseAsync(Input);

        Assert.Equal(a.Text, b.Text);
        Assert.Equal(a.Usage!.InputTokenCount, b.Usage!.InputTokenCount);
        Assert.Equal(a.Usage.OutputTokenCount, b.Usage.OutputTokenCount);
        Assert.Equal(3, a.Usage.InputTokenCount);
    }

    [Fact]
    public async Task Fail_option_throws_the_canonical_error()
    {
        var client = new SimulatedChatClient(new SimulatedOptions { FailWith = CanonicalError.ProviderError() });
        var ex = await Assert.ThrowsAsync<CanonicalErrorException>(() => client.GetResponseAsync(Input));
        Assert.Equal("provider_error", ex.Error.Code);
    }

    [Fact]
    public async Task Finish_reason_and_alternative_usage_options_apply()
    {
        var client = new SimulatedChatClient(new SimulatedOptions { FinishReason = ChatFinishReason.Length, UsageInAdditionalCounts = true });
        var r = await client.GetResponseAsync(Input);

        Assert.Equal(ChatFinishReason.Length, r.FinishReason);
        Assert.Null(r.Usage!.InputTokenCount);
        Assert.Equal(3, r.Usage.AdditionalCounts!["prompt_tokens"]);
    }

    [Fact]
    public async Task Delay_option_delays_the_response()
    {
        var client = new SimulatedChatClient(new SimulatedOptions { Delay = TimeSpan.FromMilliseconds(150) });
        var started = DateTime.UtcNow;
        await client.GetResponseAsync(Input);
        Assert.True(DateTime.UtcNow - started >= TimeSpan.FromMilliseconds(140));
    }

    [Fact]
    public void Calls_are_counted()
    {
        var options = new SimulatedOptions();
        var client = new SimulatedChatClient(options);
        client.GetResponseAsync(Input).GetAwaiter().GetResult();
        Assert.Equal(1, options.Calls);
    }
}
