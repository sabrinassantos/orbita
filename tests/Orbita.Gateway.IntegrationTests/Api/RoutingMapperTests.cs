using System.Text.Json;
using Orbita.Gateway.Api.Anthropic;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.IntegrationTests.Api;

public class RoutingMapperTests
{

    private static MessageRequest Map(string json) => AnthropicMapper.ToCanonical(JsonDocument.Parse(json).RootElement);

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
}
