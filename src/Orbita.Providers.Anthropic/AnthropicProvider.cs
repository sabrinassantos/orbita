using Anthropic;
using Anthropic.Exceptions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Providers;

namespace Orbita.Providers.Anthropic;

public static class AnthropicServiceCollectionExtensions
{
    public const string Key = "anthropic";

    /// <summary>
    /// Registra o provedor <c>anthropic</c> só se houver chave (<c>ANTHROPIC_API_KEY</c> no ambiente ou <c>dotnet user-secrets</c>).
    /// Sem chave não registra nada: o Gateway opera no Simulated, e um alias que aponte para cá falha na inicialização.
    /// </summary>
    public static IServiceCollection AddAnthropicProvider(this IServiceCollection services, string? apiKey, string? baseUrl = null, HttpMessageHandler? handler = null)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return services;
        return services.AddChatClientProvider(Key, _ => Create(apiKey, baseUrl, handler));
    }

    public static IChatClient Create(string apiKey, string? baseUrl = null, HttpMessageHandler? handler = null)
    {
        var http = new HttpClient(new RetryAfterCapture(handler ?? new HttpClientHandler()));
        var client = string.IsNullOrWhiteSpace(baseUrl)
            ? new AnthropicClient { ApiKey = apiKey, HttpClient = http, MaxRetries = 0, Timeout = TimeSpan.FromMinutes(10) }
            : new AnthropicClient { ApiKey = apiKey, HttpClient = http, MaxRetries = 0, Timeout = TimeSpan.FromMinutes(10), BaseUrl = baseUrl };
        // Timeout e retry são da resiliência do Gateway (uma Reserva, um retry): o SDK não repete nem corta antes.
        return new CanonicalErrorChatClient(client.AsIChatClient("unset"));
    }
}

/// <summary>Guarda o <c>retry-after</c> da última resposta (o SDK não o expõe na exceção).</summary>
internal sealed class RetryAfterCapture(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    internal static readonly AsyncLocal<Box?> Current = new();
    internal sealed class Box { public int? RetryAfterSeconds; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (Current.Value is { } box) box.RetryAfterSeconds = ParseRetryAfter(response);
        return response;
    }

    /// <summary><c>retry-after-ms</c> (milissegundos), <c>retry-after</c> em segundos ou em data HTTP; arredonda para cima, em segundos.</summary>
    internal static int? ParseRetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("retry-after-ms", out var ms)
            && double.TryParse(ms.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var millis) && millis >= 0)
            return (int)Math.Ceiling(millis / 1000);
        if (response.Headers.RetryAfter is { } ra)
        {
            if (ra.Delta is { } delta) return (int)Math.Ceiling(delta.TotalSeconds);
            if (ra.Date is { } date) return Math.Max(0, (int)Math.Ceiling((date - DateTimeOffset.UtcNow).TotalSeconds));
        }
        return null;
    }
}

/// <summary>
/// Converte os erros do SDK da Anthropic para o vocabulário canônico: o cliente nunca vê o formato do Provedor,
/// e a mensagem original (que pode citar a requisição) não é repassada. Não calcula custo nem encaminha <c>tools</c>.
/// </summary>
public sealed class CanonicalErrorChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var box = new RetryAfterCapture.Box();
        RetryAfterCapture.Current.Value = box;
        try
        {
            // tools só servem de sinal da Rota nesta versão: nunca vão ao Provedor.
            var clean = options?.Clone();
            if (clean is not null) { clean.Tools = null; clean.ToolMode = null; }
            return await base.GetResponseAsync(messages, clean, cancellationToken);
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
            throw new CanonicalErrorException(Map(ex, box.RetryAfterSeconds));
        }
    }

    public static CanonicalError Map(Exception ex, int? retryAfterSeconds)
    {
        if (ex is AnthropicApiException api)
        {
            var status = (int)api.StatusCode;
            if (status == 429) return CanonicalError.ProviderRateLimited(retryAfterSeconds);
            if (status >= 500 || status == 408) return CanonicalError.ProviderError(retryable: true);
            return CanonicalError.ProviderError(); // 400, 401 (chave inválida), 403, 404: repetir não adianta
        }
        // Tempo esgotado no próprio SDK ou na conexão (o token do chamador não foi cancelado).
        if (Has<TimeoutException>(ex) || Has<TaskCanceledException>(ex)) return CanonicalError.ProviderTimeout();
        // Conexão caída, DNS e afins.
        if (ex is AnthropicIOException or HttpRequestException or IOException) return CanonicalError.ProviderError(retryable: true);
        return CanonicalError.ProviderError();
    }

    private static bool Has<T>(Exception ex) where T : Exception
    {
        for (var e = ex; e is not null; e = e.InnerException) if (e is T) return true;
        return false;
    }
}
