using Microsoft.Extensions.AI;
using Orbita.Gateway.Api.Anthropic;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class MessagesTests
{
    [Fact]
    public async Task Simple_request_returns_anthropic_message_with_usage_and_request_id()
    {
        using var factory = new GatewayFactory();

        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: "Resuma esta ata"));

        Assert.Equal(200, r.Status);
        Assert.Equal("message", r.Body.GetProperty("type").GetString());
        Assert.Equal("assistant", r.Body.GetProperty("role").GetString());
        Assert.Equal("orbita-economico", r.Body.GetProperty("model").GetString());
        Assert.Equal("text", r.Body.GetProperty("content")[0].GetProperty("type").GetString());
        Assert.Contains("Resuma esta ata", r.Body.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("end_turn", r.Body.GetProperty("stop_reason").GetString());
        Assert.True(r.Body.GetProperty("usage").GetProperty("input_tokens").GetInt64() > 0);
        Assert.True(r.Body.GetProperty("usage").GetProperty("output_tokens").GetInt64() > 0);
        Assert.StartsWith("req_", r.Header("x-orbita-request-id"));
    }

    [Fact]
    public async Task Each_request_gets_its_own_request_id()
    {
        using var factory = new GatewayFactory();
        var client = factory.ClientWith(factory.Issuer.Ana());

        var a = await client.PostMessages(ApiHelpers.Message());
        var b = await client.PostMessages(ApiHelpers.Message());

        Assert.NotEqual(a.Header("x-orbita-request-id"), b.Header("x-orbita-request-id"));
    }

    [Fact]
    public async Task Unknown_alias_is_400_unknown_model_and_never_reaches_the_provider()
    {
        using var factory = new GatewayFactory();

        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message("claude-haiku-5-5"));

        Assert.Equal(400, r.Status);
        Assert.Equal("unknown_model", r.ErrorCode);
        Assert.Equal(0, factory.Simulated.Calls);
    }

    [Fact]
    public async Task Alias_outside_the_plan_is_403_and_never_reaches_the_provider()
    {
        using var factory = new GatewayFactory();

        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message("orbita-premium"));

        Assert.Equal(403, r.Status);
        Assert.Equal("alias_not_allowed", r.ErrorCode);
        Assert.Equal(0, factory.Simulated.Calls);
    }

    [Fact]
    public async Task Premium_plan_can_use_the_premium_alias()
    {
        using var factory = new GatewayFactory();
        var r = await factory.ClientWith(factory.Issuer.Bruno()).PostMessages(ApiHelpers.Message("orbita-premium"));
        Assert.Equal(200, r.Status);
        Assert.Equal(1, factory.Simulated.Calls);
    }

    [Fact]
    public async Task Stream_true_is_refused_before_alias_and_plan_even_for_an_unknown_alias()
    {
        using var factory = new GatewayFactory();

        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message("nao-existe", stream: true));

        Assert.Equal(400, r.Status);
        Assert.Equal("streaming_not_supported", r.ErrorCode);
        Assert.Equal(0, factory.Simulated.Calls);
    }

    [Fact]
    public async Task Stream_true_without_token_is_401_not_400()
    {
        using var factory = new GatewayFactory();
        var r = await factory.CreateClient().PostMessages(ApiHelpers.Message(stream: true));
        Assert.Equal(401, r.Status);
    }

    [Fact]
    public async Task Stream_true_for_an_unprovisioned_user_is_403_because_authentication_and_user_come_first()
    {
        using var factory = new GatewayFactory();
        var r = await factory.ClientWith(factory.Issuer.Token("00000000-0000-4000-8000-00000000dead", "vertice"))
            .PostMessages(ApiHelpers.Message(stream: true));
        Assert.Equal("user_not_provisioned", r.ErrorCode);
    }

    [Theory]
    [InlineData("{ nao e json")]
    [InlineData("[]")]
    public async Task Malformed_body_is_400_invalid_request(string body)
    {
        using var factory = new GatewayFactory();
        var client = factory.ClientWith(factory.Issuer.Ana());
        var response = await client.PostAsync("/v1/messages", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        var r = await ApiHelpers.Read(response);
        Assert.Equal(400, r.Status);
        Assert.Equal("invalid_request", r.ErrorCode);
    }

    [Fact]
    public async Task Body_that_is_not_valid_utf8_is_400_invalid_request_not_500()
    {
        using var factory = new GatewayFactory();
        var latin1 = System.Text.Encoding.Latin1.GetBytes("{\"model\":\"orbita-economico\",\"max_tokens\":10,\"messages\":[{\"role\":\"user\",\"content\":\"olá\"}]}");
        var content = new ByteArrayContent(latin1);
        content.Headers.ContentType = new("application/json");

        var response = await factory.ClientWith(factory.Issuer.Ana()).PostAsync("/v1/messages", content);
        var r = await ApiHelpers.Read(response);

        Assert.Equal(400, r.Status);
        Assert.Equal("invalid_request", r.ErrorCode);
        Assert.Equal(0, factory.Simulated.Calls);
    }

    [Fact]
    public async Task Missing_max_tokens_is_400_invalid_request()
    {
        using var factory = new GatewayFactory();
        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(
            new { model = "orbita-economico", messages = new[] { new { role = "user", content = "oi" } } });
        Assert.Equal("invalid_request", r.ErrorCode);
        Assert.Equal(0, factory.Simulated.Calls);
    }

    [Fact]
    public async Task Non_text_block_is_400_unsupported_content_and_is_not_silently_dropped()
    {
        using var factory = new GatewayFactory();
        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(new
        {
            model = "orbita-economico",
            max_tokens = 100,
            messages = new[]
            {
                new { role = "user", content = (object)new object[] { new { type = "image", source = new { type = "base64", data = "AAAA" } } } },
            },
        });
        Assert.Equal(400, r.Status);
        Assert.Equal("unsupported_content", r.ErrorCode);
        Assert.Equal(0, factory.Simulated.Calls);
    }

    [Fact]
    public async Task Errors_have_the_anthropic_shape_with_code_request_id_and_header()
    {
        using var factory = new GatewayFactory();
        var cases = new[]
        {
            await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message("claude-haiku-5-5")),            // 400
            await factory.CreateClient().PostMessages(ApiHelpers.Message()),                                                 // 401
            await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message("orbita-premium")),              // 403
        };

        foreach (var r in cases)
        {
            Assert.Equal("error", r.Body.GetProperty("type").GetString());
            Assert.Equal(AnthropicErrorWriter.ErrorType(r.Status), r.Body.GetProperty("error").GetProperty("type").GetString());
            Assert.False(string.IsNullOrEmpty(r.ErrorCode));
            Assert.Equal(r.ErrorCode, r.Header("x-orbita-error-code"));
            Assert.StartsWith("req_", r.RequestId);
            Assert.Equal(r.RequestId, r.Header("x-orbita-request-id"));
        }
    }

    [Fact]
    public async Task Provider_failure_is_returned_in_canonical_vocabulary_not_as_a_500()
    {
        using var factory = new GatewayFactory();
        factory.Simulated.FailWith = Orbita.Gateway.Core.Errors.CanonicalError.ProviderTimeout();

        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message());

        Assert.Equal(504, r.Status);
        Assert.Equal("provider_timeout", r.ErrorCode);
    }

    [Fact]
    public async Task Provider_with_a_different_vocabulary_reaches_the_client_in_anthropic_format()
    {
        using var factory = new GatewayFactory();
        factory.Simulated.FinishReason = ChatFinishReason.Length; // "length" em vez de "max_tokens"
        factory.Simulated.UsageInAdditionalCounts = true;         // uso em contadores próprios

        var r = await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: "um dois três"));

        Assert.Equal(200, r.Status);
        Assert.Equal("max_tokens", r.Body.GetProperty("stop_reason").GetString());
        Assert.Equal(3, r.Body.GetProperty("usage").GetProperty("input_tokens").GetInt64());
        Assert.True(r.Body.GetProperty("usage").GetProperty("output_tokens").GetInt64() > 0);
    }

    [Theory]
    [InlineData(CatalogKind.SimulatedAsAnthropic)]
    [InlineData(CatalogKind.SimulatedAsOpenAi)]
    public async Task Same_decisions_with_either_simulated_catalog(CatalogKind kind)
    {
        using var factory = new GatewayFactory(catalog: kind);
        var ana = factory.ClientWith(factory.Issuer.Ana());

        var ok = await ana.PostMessages(ApiHelpers.Message(text: "mesmo texto"));
        var unknown = await ana.PostMessages(ApiHelpers.Message("claude-haiku-5-5"));
        var denied = await ana.PostMessages(ApiHelpers.Message("orbita-premium"));

        Assert.Equal(200, ok.Status);
        Assert.Equal("Resposta simulada: mesmo texto", ok.Body.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal(("unknown_model", 400), (unknown.ErrorCode, unknown.Status));
        Assert.Equal(("alias_not_allowed", 403), (denied.ErrorCode, denied.Status));
    }

    [Fact]
    public async Task Two_gateway_instances_over_the_same_database_answer_equivalently()
    {
        using var first = new GatewayFactory();
        using var second = new GatewayFactory();

        var a = await first.ClientWith(first.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: "igual"));
        var b = await second.ClientWith(second.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: "igual"));
        var a2 = await first.ClientWith(first.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: "igual"));

        string Essence(ApiResult r) => r.Body.GetProperty("content")[0].GetProperty("text").GetString() + "|" + r.Body.GetProperty("usage");
        Assert.Equal(Essence(a), Essence(b));
        Assert.Equal(Essence(a), Essence(a2));
    }

    [Fact]
    public async Task Log_has_metadata_but_never_the_prompt_or_the_response()
    {
        using var factory = new GatewayFactory();
        const string secretPrompt = "frase-unica-que-nao-pode-vazar-9f3a";

        await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: secretPrompt));

        var all = string.Join("\n", factory.Logs.Lines);
        Assert.DoesNotContain(secretPrompt, all);
        Assert.Contains(factory.Logs.Lines, l => l.Contains("request_id=req_") && l.Contains("tenant_id=vertice")
            && l.Contains($"user_id={TestIssuer.AnaSub}") && l.Contains("team_id=") && l.Contains("alias=orbita-economico"));
    }

    [Fact]
    public void Finish_reason_vocabulary_is_converted_only_at_the_anthropic_edge()
    {
        Assert.Equal("end_turn", AnthropicMapper.StopReason(ChatFinishReason.Stop));
        Assert.Equal("max_tokens", AnthropicMapper.StopReason(ChatFinishReason.Length));
        Assert.Equal("tool_use", AnthropicMapper.StopReason(ChatFinishReason.ToolCalls));
        Assert.Equal("refusal", AnthropicMapper.StopReason(ChatFinishReason.ContentFilter));
        Assert.Equal("end_turn", AnthropicMapper.StopReason(null));
    }
}
