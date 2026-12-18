using System.Text.Json;
using Orbita.Gateway.Api.Anthropic;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.UnitTests.Api;

public class RoutingMapperTests
{

    private static MessageRequest Map(string json) => AnthropicMapper.ToCanonical(JsonSerializer.Deserialize<AnthropicRequest>(json)!);

    [Fact]
    public void Mapper_flags_tools_only_when_there_is_at_least_one()
    {
        const string head = "\"model\":\"orbita-auto\",\"max_tokens\":10,\"messages\":[{\"role\":\"user\",\"content\":\"oi\"}]";
        Assert.True(Map($"{{{head},\"tools\":[{{\"name\":\"f\",\"input_schema\":{{}}}}]}}").HasTools);
        Assert.False(Map($"{{{head},\"tools\":[]}}").HasTools);
        Assert.False(Map($"{{{head}}}").HasTools);
    }

    [Fact]
    public void Tool_use_block_in_a_message_is_still_unsupported_content()
    {
        var r = Map("{\"model\":\"m\",\"max_tokens\":1,\"messages\":[{\"role\":\"assistant\",\"content\":[{\"type\":\"tool_use\",\"id\":\"t\",\"name\":\"f\",\"input\":{}}]}]}");
        Assert.True(r.HasUnsupportedContent);
    }

    private static async Task<(MessageRequest Request, CanonicalError? Error)> Read(string json) =>
        await AnthropicRequestReader.ReadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)), CancellationToken.None);

    [Fact]
    public void Typed_request_maps_model_stream_options_and_system_in_both_shapes()
    {
        var r = Map("{\"model\":\"orbita-auto\",\"stream\":true,\"max_tokens\":7,\"temperature\":0.5,\"system\":[{\"type\":\"text\",\"text\":\"regras\"}],\"messages\":[{\"role\":\"user\",\"content\":\"oi\"}]}");
        Assert.Equal("orbita-auto", r.Model);
        Assert.True(r.Stream);
        Assert.Equal(7, r.Options.MaxOutputTokens);
        Assert.Equal(0.5f, r.Options.Temperature);
        Assert.Equal(["regras", "oi"], r.Messages.Select(m => m.Text));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"max_tokens\":\"dez\"}")]
    [InlineData("{\"messages\":\"oi\"}")]
    [InlineData("{\"messages\":[{\"role\":\"user\"}]}")]
    [InlineData("{\"messages\":[{\"role\":\"system\",\"content\":\"x\"}]}")]
    public async Task Wrongly_typed_or_incomplete_bodies_are_the_clients_error(string json)
    {
        var (_, error) = await Read(json);
        Assert.Equal(ErrorCodes.InvalidRequest, error?.Code);
    }
}
