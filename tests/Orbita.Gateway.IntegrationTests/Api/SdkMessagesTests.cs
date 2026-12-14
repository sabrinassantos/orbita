using System.Text.Json;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Microsoft.Extensions.AI;
using Orbita.Gateway.Api;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Contrato com o SDK oficial da Anthropic: o SDK é o único cliente, nenhum JSON é montado à mão.</summary>
public class SdkMessagesTests
{
    private static long WordCount(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    [Fact]
    public async Task The_sdk_deserializes_a_complete_message()
    {
        using var f = new GatewayFactory();
        var sdk = f.AsAna();

        var message = await sdk.Messages.Create(SdkRequests.Text());

        Assert.False(string.IsNullOrWhiteSpace(message.ID));
        Assert.Equal("assistant", message.Role.ToString());
        Assert.False(string.IsNullOrWhiteSpace(message.Model));
        var text = Assert.Single(message.Content).Value as TextBlock;
        Assert.Equal("Resposta simulada: Olá, mundo", text!.Text);
        Assert.Equal("end_turn", message.StopReason?.Raw());
        // O Simulated conta palavras: entrada = o prompt, saída = a resposta.
        Assert.Equal(WordCount(SdkRequests.DefaultText), message.Usage.InputTokens);
        Assert.Equal(WordCount("Resposta simulada: " + SdkRequests.DefaultText), message.Usage.OutputTokens);
    }

    [Fact]
    public async Task A_provider_that_ends_with_length_reaches_the_sdk_as_max_tokens()
    {
        using var f = new GatewayFactory();
        f.Simulated.FinishReason = ChatFinishReason.Length;

        var message = await f.AsAna().Messages.Create(SdkRequests.Text());

        Assert.Equal("max_tokens", message.StopReason?.Raw());
    }

    [Fact]
    public async Task Each_request_has_its_own_request_id_header()
    {
        using var f = new GatewayFactory();
        var sdk = f.AsAna();

        var first = await sdk.WithRawResponse.Messages.Create(SdkRequests.Text());
        var second = await sdk.WithRawResponse.Messages.Create(SdkRequests.Text());

        var a = first.RawMessage.Headers.GetValues(RequestIdMiddleware.HeaderName).Single();
        var b = second.RawMessage.Headers.GetValues(RequestIdMiddleware.HeaderName).Single();
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task The_same_token_works_as_api_key_and_as_bearer_auth_token_and_is_served_as_ana()
    {
        using var f = new GatewayFactory();
        var token = f.Issuer.Ana(SdkClients.SdkClientId);

        var viaKey = await f.WithApiKey(token).WithRawResponse.Messages.Create(SdkRequests.Text());
        var viaBearer = await f.WithAuthToken(token).WithRawResponse.Messages.Create(SdkRequests.Text());

        foreach (var response in new[] { viaKey, viaBearer })
        {
            var requestId = response.RawMessage.Headers.GetValues(RequestIdMiddleware.HeaderName).Single();
            var row = JsonDocument.Parse((await AuditSamples.RowJsonAsync("vertice", requestId))!).RootElement;
            Assert.Equal(TestIssuer.AnaSub, row.GetProperty("user_id").GetString());
            Assert.Equal("ok", row.GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task An_application_outside_the_front_table_is_served_without_a_front()
    {
        using var f = new GatewayFactory();
        var response = await f.AsAna().WithRawResponse.Messages.Create(SdkRequests.Text());
        var requestId = response.RawMessage.Headers.GetValues(RequestIdMiddleware.HeaderName).Single();

        var json = await AuditSamples.RowJsonAsync("vertice", requestId);

        Assert.NotNull(json);
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(json).RootElement.GetProperty("frente").ValueKind);
    }

    [Fact]
    public async Task An_sdk_without_a_valid_credential_gets_401_with_a_readable_code()
    {
        using var f = new GatewayFactory();

        var ex = await Assert.ThrowsAsync<AnthropicUnauthorizedException>(
            () => f.WithApiKey("token-invalido").Messages.Create(SdkRequests.Text()));

        Assert.Equal("unauthenticated", SdkErrors.CodeOf(ex));
    }

    [Fact]
    public async Task The_contract_is_served_by_the_simulated_provider_and_needs_no_provider_key()
    {
        using var f = new GatewayFactory();
        var response = await f.AsAna().WithRawResponse.Messages.Create(SdkRequests.Text());
        var requestId = response.RawMessage.Headers.GetValues(RequestIdMiddleware.HeaderName).Single();

        var row = JsonDocument.Parse((await AuditSamples.RowJsonAsync("vertice", requestId))!).RootElement;

        Assert.Equal(1, f.Simulated.Calls); // quem atendeu foi o Simulated, sem rede e sem chave de provedor
        Assert.Equal("simulated", row.GetProperty("provider").GetString());
    }

    [Fact]
    public async Task The_headers_the_sdk_sends_do_not_change_the_result()
    {
        using var f = new GatewayFactory();
        var spy = new HttpSpy();

        var message = await f.AsAna(spy: spy).Messages.Create(SdkRequests.Text());

        Assert.Equal("Resposta simulada: " + SdkRequests.DefaultText, ((TextBlock)message.Content.Single().Value!).Text);
        Assert.True(spy.RequestHeaders.ContainsKey("anthropic-version"), "o SDK deve enviar anthropic-version");
        Assert.Contains(spy.RequestHeaders.Keys, k => k.StartsWith("x-stainless-"));
        Assert.True(spy.RequestHeaders.ContainsKey("x-stainless-retry-count"), "o SDK deve enviar x-stainless-retry-count");
    }
}
