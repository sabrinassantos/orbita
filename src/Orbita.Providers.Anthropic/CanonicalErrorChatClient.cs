using Anthropic.Exceptions;
using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Providers.Anthropic;

/// <summary>
/// Converte os erros do SDK da Anthropic para o vocabulário canônico: o cliente nunca vê o formato do Provedor,
/// e a mensagem original (que pode citar a requisição) não é repassada. Não calcula custo.
/// </summary>
public sealed class CanonicalErrorChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Cancelamento do cliente ou timeout da resiliência, mesmo que o SDK o tenha embrulhado em outra exceção:
            // nunca vira provider_error (que seria repetido). Quem decide é o ResilientChatClient.
            throw new OperationCanceledException(cancellationToken);
        }
        catch (CanonicalErrorException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CanonicalErrorException(Map(ex));
        }
    }

    public static CanonicalError Map(Exception ex)
    {
        // O handler HTTP troca o 429 por esta exceção, com o retry-after já lido; ela pode vir embrulhada pelo SDK.
        if (Find<ProviderRateLimitedException>(ex) is { } limited) return CanonicalError.ProviderRateLimited(limited.RetryAfterSeconds);
        if (ex is AnthropicApiException api)
        {
            var status = (int)api.StatusCode;
            if (status == 429) return CanonicalError.ProviderRateLimited(null);
            if (status >= 500 || status == 408) return CanonicalError.ProviderError(retryable: true);
            return CanonicalError.ProviderError(); // 400, 401 (chave inválida), 403, 404: repetir não adianta
        }
        // Tempo esgotado no próprio SDK ou na conexão (o token do chamador não foi cancelado).
        if (Find<TimeoutException>(ex) is not null || Find<TaskCanceledException>(ex) is not null) return CanonicalError.ProviderTimeout();
        // Conexão caída, DNS e afins.
        if (ex is AnthropicIOException or HttpRequestException or IOException) return CanonicalError.ProviderError(retryable: true);
        return CanonicalError.ProviderError();
    }

    private static T? Find<T>(Exception ex) where T : Exception
    {
        for (var e = ex; e is not null; e = e.InnerException) if (e is T found) return found;
        return null;
    }
}
