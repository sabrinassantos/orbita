using System.Net;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Providers;
using Orbita.Providers.Anthropic;

namespace Orbita.Gateway.UnitTests.Core;

/// <summary>Adaptador da Anthropic contra um servidor HTTP falso: sem rede e sem chave real.</summary>
public class AnthropicProviderTests
{
    private const string FakeKey = "sk-ant-chave-falsa-de-teste";

    private sealed class FakeApi(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body, Action<HttpResponseMessage>? headers = null)
    {
        var r = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        headers?.Invoke(r);
        return r;
    }

    private const string Ok = """
        {"id":"msg_1","type":"message","role":"assistant","model":"m","content":[{"type":"text","text":"oi"}],
         "stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":12,"output_tokens":7}}
        """;

    private static IChatClient Client(FakeApi api) => AnthropicServiceCollectionExtensions.Create(FakeKey, "https://api.fake.test", api);
    private static readonly List<ChatMessage> Msgs = [new(ChatRole.User, "olá")];
    private static ChatOptions Options() => new() { ModelId = "claude-haiku-5-5", MaxOutputTokens = 50 };

    private static async Task<CanonicalError> Fail(FakeApi api)
    {
        var ex = await Assert.ThrowsAsync<CanonicalErrorException>(() => Client(api).GetResponseAsync(Msgs, Options()));
        return ex.Error;
    }

    [Fact]
    public async Task Success_returns_text_and_token_usage_without_any_cost()
    {
        var response = await Client(new FakeApi(_ => Json(HttpStatusCode.OK, Ok))).GetResponseAsync(Msgs, Options());

        Assert.Equal("oi", response.Text);
        Assert.Equal(12, response.Usage!.InputTokenCount);
        Assert.Equal(7, response.Usage.OutputTokenCount);
    }

    [Fact]
    public async Task Tools_are_never_forwarded_to_the_provider()
    {
        var api = new FakeApi(_ => Json(HttpStatusCode.OK, Ok));
        var options = Options();
        options.Tools = [AIFunctionFactory.Create(() => "x", "buscar_ata")];

        await Client(api).GetResponseAsync(Msgs, options);

        Assert.DoesNotContain("buscar_ata", api.Bodies.Single());
        Assert.DoesNotContain("\"tools\"", api.Bodies.Single());
    }

    [Fact]
    public async Task Provider_429_becomes_provider_rate_limited_with_the_retry_after()
    {
        var error = await Fail(new FakeApi(_ => Json((HttpStatusCode)429, """{"type":"error","error":{"type":"rate_limit_error","message":"slow down"}}""",
            r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3)))));

        Assert.Equal(("provider_rate_limited", 429, 3, true), (error.Code, error.Status, error.RetryAfterSeconds, error.Retryable));
    }

    [Fact]
    public async Task Provider_retry_after_ms_is_read_and_rounded_up_to_seconds()
    {
        var error = await Fail(new FakeApi(_ => Json((HttpStatusCode)429, """{"type":"error","error":{"type":"rate_limit_error","message":"x"}}""",
            r => r.Headers.Add("retry-after-ms", "1500"))));

        Assert.Equal(2, error.RetryAfterSeconds);
    }

    [Fact]
    public async Task Provider_retry_after_as_an_http_date_is_read()
    {
        var error = await Fail(new FakeApi(_ => Json((HttpStatusCode)429, """{"type":"error","error":{"type":"rate_limit_error","message":"x"}}""",
            r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddSeconds(30)))));

        Assert.InRange(error.RetryAfterSeconds!.Value, 28, 31);
    }

    [Fact]
    public async Task Provider_429_without_any_retry_after_has_none_here_and_the_resilience_adds_a_default()
    {
        var error = await Fail(new FakeApi(_ => Json((HttpStatusCode)429, """{"type":"error","error":{"type":"rate_limit_error","message":"x"}}""")));

        Assert.Null(error.RetryAfterSeconds);
        Assert.True(error.Retryable);
    }

    [Fact]
    public async Task Timeout_inside_the_http_call_becomes_provider_timeout_and_is_not_retryable()
    {
        var error = await Fail(new FakeApi(_ => throw new TaskCanceledException("tempo esgotado", new TimeoutException())));

        Assert.Equal(("provider_timeout", 504, false), (error.Code, error.Status, error.Retryable));
    }

    [Fact]
    public async Task Cancelled_token_is_never_mapped_to_a_provider_error_even_if_the_sdk_wraps_it()
    {
        using var cts = new CancellationTokenSource();
        var api = new FakeApi(_ => { cts.Cancel(); throw new HttpRequestException("abortada"); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(api).GetResponseAsync(Msgs, Options(), cts.Token));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(529)]
    [InlineData(503)]
    public async Task Provider_5xx_becomes_a_retryable_provider_error(int status)
    {
        var error = await Fail(new FakeApi(_ => Json((HttpStatusCode)status, """{"type":"error","error":{"type":"api_error","message":"boom"}}""")));

        Assert.Equal(("provider_error", 502, true), (error.Code, error.Status, error.Retryable));
    }

    [Fact]
    public async Task Invalid_key_401_is_a_non_retryable_provider_error_and_the_key_is_not_leaked()
    {
        var error = await Fail(new FakeApi(_ => Json(HttpStatusCode.Unauthorized,
            "{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key " + FakeKey + "\"}}")));

        Assert.Equal(("provider_error", false), (error.Code, error.Retryable));
        Assert.DoesNotContain(FakeKey, error.Message);
        Assert.DoesNotContain("authentication_error", error.Message);
    }

    [Fact]
    public async Task Bad_request_400_is_not_retryable()
    {
        var error = await Fail(new FakeApi(_ => Json(HttpStatusCode.BadRequest, """{"type":"error","error":{"type":"invalid_request_error","message":"x"}}""")));

        Assert.False(error.Retryable);
    }

    [Fact]
    public async Task Connection_failure_is_a_retryable_provider_error()
    {
        var error = await Fail(new FakeApi(_ => throw new HttpRequestException("sem rede")));

        Assert.Equal(("provider_error", true), (error.Code, error.Retryable));
    }

    [Fact]
    public async Task The_sdk_does_not_retry_on_its_own()
    {
        var api = new FakeApi(_ => Json(HttpStatusCode.InternalServerError, """{"type":"error","error":{"type":"api_error","message":"x"}}"""));

        await Fail(api);

        Assert.Single(api.Bodies);
    }

    [Fact]
    public void Without_a_key_nothing_is_registered()
    {
        var services = new ServiceCollection().AddAnthropicProvider(apiKey: null);
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();

        Assert.DoesNotContain("anthropic", sp.GetRequiredService<IChatClientFactory>().RegisteredProviders);
    }

    [Fact]
    public void With_a_key_the_anthropic_provider_is_registered()
    {
        var services = new ServiceCollection().AddAnthropicProvider(FakeKey);
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();

        Assert.Contains("anthropic", sp.GetRequiredService<IChatClientFactory>().RegisteredProviders);
    }
}
