using System.Text.Json;
using System.Text.Json.Serialization;

namespace Orbita.Gateway.Api.Anthropic;

/// <summary>
/// Corpo de <c>/v1/messages</c> como a Anthropic o define. Só os campos que o Gateway usa; os demais são ignorados.
/// <c>system</c>, <c>content</c> e <c>tools</c> aceitam mais de uma forma (texto ou lista de blocos), por isso ficam como <see cref="JsonElement"/>.
/// </summary>
public sealed record AnthropicRequest(
    [property: JsonPropertyName("model")] string? Model = null,
    [property: JsonPropertyName("stream")] bool? Stream = null,
    [property: JsonPropertyName("max_tokens")] int? MaxTokens = null,
    [property: JsonPropertyName("temperature")] double? Temperature = null,
    [property: JsonPropertyName("system")] JsonElement System = default,
    [property: JsonPropertyName("messages")] List<AnthropicMessage>? Messages = null,
    [property: JsonPropertyName("tools")] JsonElement Tools = default);

/// <summary>Uma mensagem do pedido. <c>content</c> é texto ou lista de blocos; ausente fica como <see cref="JsonValueKind.Undefined"/>.</summary>
public sealed record AnthropicMessage(
    [property: JsonPropertyName("role")] string? Role = null,
    [property: JsonPropertyName("content")] JsonElement Content = default);
