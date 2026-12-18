using System.Text.Json;
using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Api.Anthropic;

/// <summary>Adaptador de entrada: formato da API da Anthropic ⇄ modelo canônico (Microsoft.Extensions.AI).</summary>
public static class AnthropicMapper
{
    /// <summary>Converte o corpo de <c>/v1/messages</c>. Só blocos de texto; outros marcam o pedido como não suportado.</summary>
    public static MessageRequest ToCanonical(AnthropicRequest body)
    {
        var messages = new List<ChatMessage>();
        var unsupported = ReadSystem(body.System, messages);
        unsupported |= ReadMessages(body.Messages, messages);

        return new MessageRequest
        {
            Model = body.Model,
            Stream = body.Stream == true,
            Messages = messages,
            Options = ReadOptions(body),
            HasUnsupportedContent = unsupported,
            HasTools = body.Tools.ValueKind == JsonValueKind.Array && body.Tools.GetArrayLength() > 0,
        };
    }

    private static bool ReadSystem(JsonElement system, List<ChatMessage> messages)
    {
        if (system.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return false;
        var (text, unsupported) = ReadContent(system);
        if (text.Length > 0) messages.Add(new ChatMessage(ChatRole.System, text));
        return unsupported;
    }

    private static bool ReadMessages(List<AnthropicMessage>? list, List<ChatMessage> messages)
    {
        var unsupported = false;
        foreach (var m in list ?? [])
        {
            if (m?.Role is not (Wire.User or Wire.Assistant))
                throw new CanonicalErrorException(CanonicalError.InvalidRequest("Cada mensagem exige 'role' igual a 'user' ou 'assistant'."));
            if (m.Content.ValueKind == JsonValueKind.Undefined)
                throw new CanonicalErrorException(CanonicalError.InvalidRequest("Cada mensagem exige 'content'."));
            var (text, bad) = ReadContent(m.Content);
            unsupported |= bad;
            messages.Add(new ChatMessage(m.Role == Wire.User ? ChatRole.User : ChatRole.Assistant, text));
        }
        return unsupported;
    }

    private static ChatOptions ReadOptions(AnthropicRequest body) => new()
    {
        MaxOutputTokens = body.MaxTokens,
        Temperature = body.Temperature is { } t ? (float)t : null,
    };

    private static (string Text, bool Unsupported) ReadContent(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String) return (content.GetString() ?? "", false);
        if (content.ValueKind != JsonValueKind.Array)
            throw new CanonicalErrorException(CanonicalError.InvalidRequest("'content' deve ser texto ou lista de blocos."));

        var parts = new List<string>();
        var unsupported = false;
        foreach (var block in content.EnumerateArray())
        {
            var type = block.ValueKind == JsonValueKind.Object && block.TryGetProperty(Wire.Type, out var t) ? t.GetString() : null;
            if (type == Wire.Text && block.TryGetProperty(Wire.Text, out var text)) parts.Add(text.GetString() ?? "");
            else unsupported = true;
        }
        return (string.Join("\n", parts), unsupported);
    }

    /// <summary>Só a borda converte o vocabulário do IChatClient para os campos da API da Anthropic.</summary>
    public static string StopReason(ChatFinishReason? reason)
    {
        if (reason == ChatFinishReason.Length) return "max_tokens";
        if (reason == ChatFinishReason.ToolCalls) return "tool_use";
        if (reason == ChatFinishReason.ContentFilter) return "refusal";
        return "end_turn";
    }

    public static MessageResponse ToResponse(RequestContext context) => new(
        Id: "msg_" + context.RequestId.Replace("req_", ""),
        Type: "message",
        Role: Wire.Assistant,
        Model: context.Model!.Alias,
        Content: [new ContentBlock(Wire.Text, context.Response!.Text)],
        StopReason: StopReason(context.Response.FinishReason),
        StopSequence: null,
        Usage: new UsageTokens(context.Usage!.InputTokens, context.Usage.OutputTokens));

    /// <summary>Nomes de campos de bloco e papéis do formato da Anthropic (só a borda os conhece).</summary>
    private static class Wire
    {
        public const string Type = "type", Text = "text";
        public const string User = "user", Assistant = "assistant";
    }
}
