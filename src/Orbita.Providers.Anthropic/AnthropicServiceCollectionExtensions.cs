using Anthropic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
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
        var http = new HttpClient(new RateLimitHandler(handler ?? new HttpClientHandler()));
        var client = string.IsNullOrWhiteSpace(baseUrl)
            ? new AnthropicClient { ApiKey = apiKey, HttpClient = http, MaxRetries = 0, Timeout = TimeSpan.FromMinutes(10) }
            : new AnthropicClient { ApiKey = apiKey, HttpClient = http, MaxRetries = 0, Timeout = TimeSpan.FromMinutes(10), BaseUrl = baseUrl };
        // Timeout e retry são da resiliência do Gateway (uma Reserva, um retry): o SDK não repete nem corta antes.
        return new CanonicalErrorChatClient(client.AsIChatClient("unset"));
    }
}
