using Microsoft.Extensions.AI;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Pedido já no modelo canônico (tipos do Microsoft.Extensions.AI), sem campos de nenhum formato de entrada.</summary>
public sealed class MessageRequest
{
    public string? Model { get; init; }
    public bool Stream { get; init; }
    public IList<ChatMessage> Messages { get; init; } = [];
    public ChatOptions Options { get; init; } = new();
    public bool HasUnsupportedContent { get; init; }

    /// <summary>O pedido traz ao menos uma definição de <c>tools</c>. No MVA serve só de sinal da Rota.</summary>
    public bool HasTools { get; init; }
}
