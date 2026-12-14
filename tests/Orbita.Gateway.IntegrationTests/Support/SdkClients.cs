using Anthropic;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Cria o <c>AnthropicClient</c> oficial apontado para o Gateway de teste (mesmo caminho do SDK real, sem porta de rede).</summary>
public static class SdkClients
{
    /// <summary><c>client_id</c> (<c>azp</c>) de uma aplicação fora da tabela de Frentes, como o SDK chamando direto.</summary>
    public const string SdkClientId = "anthropic-sdk";

    /// <summary>Por padrão sem retry, para medir uma tentativa só. Token em <c>ApiKey</c> (<c>x-api-key</c>).</summary>
    public static AnthropicClient WithApiKey(this GatewayFactory f, string token, int maxRetries = 0, HttpSpy? spy = null) =>
        Create(f, maxRetries, apiKey: token, authToken: null, spy);

    /// <summary>Token em <c>AuthToken</c> (<c>Authorization: Bearer</c>).</summary>
    public static AnthropicClient WithAuthToken(this GatewayFactory f, string token, int maxRetries = 0) =>
        Create(f, maxRetries, apiKey: null, authToken: token);

    /// <summary>Ana (Plano básico, <c>vertice</c>) chamando pelo SDK, com <c>azp</c> fora da tabela de Frentes.</summary>
    public static AnthropicClient AsAna(this GatewayFactory f, int maxRetries = 0, HttpSpy? spy = null) =>
        f.WithApiKey(f.Issuer.Ana(SdkClientId), maxRetries, spy);

    /// <summary>Bruno (Plano premium, <c>acme</c>) chamando pelo SDK, com <c>azp</c> fora da tabela de Frentes.</summary>
    public static AnthropicClient AsBruno(this GatewayFactory f, int maxRetries = 0) =>
        f.WithApiKey(f.Issuer.Bruno(SdkClientId), maxRetries);

    private static AnthropicClient Create(GatewayFactory f, int maxRetries, string? apiKey, string? authToken, HttpSpy? spy = null) => new()
    {
        HttpClient = spy is null ? f.CreateClient() : f.CreateDefaultClient(spy),
        BaseUrl = "http://localhost",
        ApiKey = apiKey,
        AuthToken = authToken,
        MaxRetries = maxRetries,
    };
}

/// <summary>Guarda os headers do último pedido e da última resposta que passaram pelo SDK, para provar o que o SDK envia e recebe.</summary>
public sealed class HttpSpy : DelegatingHandler
{
    public IReadOnlyDictionary<string, string> RequestHeaders { get; private set; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> ResponseHeaders { get; private set; } = new Dictionary<string, string>();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestHeaders = Flatten(request.Headers);
        var response = await base.SendAsync(request, cancellationToken);
        ResponseHeaders = Flatten(response.Headers);
        return response;
    }

    private static Dictionary<string, string> Flatten(System.Net.Http.Headers.HttpHeaders headers) =>
        headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
}
