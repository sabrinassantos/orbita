using System.Text.Json;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Api.Anthropic;

/// <summary>Lê o corpo de <c>/v1/messages</c> e o converte para o modelo canônico. Não conhece HTTP além do fluxo de bytes: testável sem host.</summary>
public static class AnthropicRequestReader
{
    /// <summary>
    /// Devolve o Pedido canônico ou o erro do cliente. Com erro, o Pedido vem vazio (só serve para a linha de auditoria).
    /// JSON malformado ou texto que não é UTF-8 válido é erro do cliente, nunca 500.
    /// </summary>
    public static async Task<(MessageRequest Request, CanonicalError? Error)> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        try
        {
            var dto = await JsonSerializer.DeserializeAsync<AnthropicRequest>(body, cancellationToken: cancellationToken)
                ?? throw new CanonicalErrorException(CanonicalError.InvalidRequest("O corpo deve ser um objeto JSON."));
            return (AnthropicMapper.ToCanonical(dto), null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return (new MessageRequest(), CanonicalError.InvalidRequest("Corpo JSON inválido (confira a sintaxe e a codificação UTF-8)."));
        }
        catch (CanonicalErrorException ex)
        {
            return (new MessageRequest(), ex.Error);
        }
    }
}
