using System.Text.Json;
using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Api.Anthropic;

/// <summary>Adaptador de entrada: formato da API da Anthropic ⇄ modelo canônico (Microsoft.Extensions.AI).</summary>
public static class AnthropicMapper
{
    /// <summary>Converte o corpo de <c>/v1/messages</c>. Só blocos de texto; outros marcam o pedido como não suportado.</summary>
    public static MessageRequest ToCanonical(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
            throw new CanonicalErrorException(CanonicalError.InvalidRequest("O corpo deve ser um objeto JSON."));

        var messages = new List<ChatMessage>();
        var unsupported = ReadSystem(body, messages);
        unsupported |= ReadMessages(body, messages);

        return new MessageRequest
        {
            Model = body.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String ? model.GetString() : null,
            Stream = body.TryGetProperty("stream", out var stream) && stream.ValueKind == JsonValueKind.True,
            Messages = messages,
            Options = ReadOptions(body),
            HasUnsupportedContent = unsupported,
            HasTools = body.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Array && tools.GetArrayLength() > 0,
        };
    }

    private static bool ReadSystem(JsonElement body, List<ChatMessage> messages)
    {
        if (!body.TryGetProperty("system", out var system) || system.ValueKind == JsonValueKind.Null) return false;
        var (text, unsupported) = ReadContent(system);
        if (text.Length > 0) messages.Add(new ChatMessage(ChatRole.System, text));
        return unsupported;
    }

    private static bool ReadMessages(JsonElement body, List<ChatMessage> messages)
    {
        if (!body.TryGetProperty("messages", out var list)) return false;
        if (list.ValueKind != JsonValueKind.Array)
            throw new CanonicalErrorException(CanonicalError.InvalidRequest("O campo 'messages' deve ser uma lista."));

        var unsupported = false;
        foreach (var m in list.EnumerateArray())
        {
            var role = m.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            if (role is not ("user" or "assistant"))
                throw new CanonicalErrorException(CanonicalError.InvalidRequest("Cada mensagem exige 'role' igual a 'user' ou 'assistant'."));
            if (!m.TryGetProperty("content", out var content))
                throw new CanonicalErrorException(CanonicalError.InvalidRequest("Cada mensagem exige 'content'."));
            var (text, bad) = ReadContent(content);
            unsupported |= bad;
            messages.Add(new ChatMessage(role == "user" ? ChatRole.User : ChatRole.Assistant, text));
        }
        return unsupported;
    }

    private static ChatOptions ReadOptions(JsonElement body)
    {
        var options = new ChatOptions();
        if (body.TryGetProperty("max_tokens", out var max) && max.ValueKind == JsonValueKind.Number && max.TryGetInt32(out var mt))
            options.MaxOutputTokens = mt;
        if (body.TryGetProperty("temperature", out var temp) && temp.ValueKind == JsonValueKind.Number)
            options.Temperature = (float)temp.GetDouble();
        return options;
    }

    private static (string Text, bool Unsupported) ReadContent(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String) return (content.GetString() ?? "", false);
        if (content.ValueKind != JsonValueKind.Array)
            throw new CanonicalErrorException(CanonicalError.InvalidRequest("'content' deve ser texto ou lista de blocos."));

        var parts = new List<string>();
        var unsupported = false;
        foreach (var block in content.EnumerateArray())
        {
            var type = block.ValueKind == JsonValueKind.Object && block.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type == "text" && block.TryGetProperty("text", out var text)) parts.Add(text.GetString() ?? "");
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

    public static object ToResponse(RequestContext context) => new
    {
        id = "msg_" + context.RequestId.Replace("req_", ""),
        type = "message",
        role = "assistant",
        model = context.Model!.Alias,
        content = new[] { new { type = "text", text = context.Response!.Text } },
        stop_reason = StopReason(context.Response.FinishReason),
        stop_sequence = (string?)null,
        usage = new { input_tokens = context.Usage!.InputTokens, output_tokens = context.Usage.OutputTokens },
    };
}
