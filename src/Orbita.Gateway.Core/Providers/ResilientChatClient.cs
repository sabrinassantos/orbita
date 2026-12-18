using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Providers;

/// <summary>
/// Timeout por chamada e no máximo um retry com backoff, só para falha transitória do Provedor
/// (<see cref="CanonicalError.Retryable"/>: conexão, 429, 5xx). Timeout, cancelamento do cliente e erro definitivo não repetem.
/// O retry acontece dentro da mesma chamada do pipeline, então reaproveita a mesma Reserva.
/// </summary>
public sealed class ResilientChatClient(IChatClient inner, ResilienceOptions options, TimeProvider time) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? chatOptions = null, CancellationToken cancellationToken = default)
    {
        var list = messages as IList<ChatMessage> ?? messages.ToList();
        var attempt = 0;
        while (true)
        {
            try
            {
                return await CallOnceAsync(list, chatOptions, cancellationToken);
            }
            catch (CanonicalErrorException ex) when (ex.Error.Retryable && attempt < options.MaxRetries)
            {
                attempt++;
                var wait = Backoff(ex.Error);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, time, cancellationToken);
            }
            catch (CanonicalErrorException ex) when (ex.Error is { Code: ErrorCodes.ProviderRateLimited, RetryAfterSeconds: null })
            {
                // O cliente precisa de um retry-after mesmo quando o Provedor não mandou: usa o teto de espera.
                var fallback = Math.Max(1, (int)Math.Ceiling(options.RetryAfterCap.TotalSeconds));
                throw new CanonicalErrorException(ex.Error with { RetryAfterSeconds = fallback });
            }
        }
    }

    private async Task<ChatResponse> CallOnceAsync(IList<ChatMessage> messages, ChatOptions? chatOptions, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(options.ProviderTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await inner.GetResponseAsync(messages, chatOptions, linked.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new CanonicalErrorException(CanonicalError.ProviderTimeout());
        }
    }

    private TimeSpan Backoff(CanonicalError error)
    {
        var wanted = error.RetryAfterSeconds is { } s ? TimeSpan.FromSeconds(s) : options.BackoffBase;
        return wanted < options.RetryAfterCap ? wanted : options.RetryAfterCap;
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? chatOptions = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming fora do MVA.");

    public object? GetService(Type serviceType, object? serviceKey = null) => inner.GetService(serviceType, serviceKey);

    public void Dispose() { }
}
