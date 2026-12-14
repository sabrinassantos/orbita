using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace Orbita.Dev.Cli;

/// <summary>Fala com o Gateway só por HTTP: o SDK oficial para `/v1/messages` e o HttpClient para `/dev/token` e `/v1/usage`. Sem chave de provedor.</summary>
public sealed class GatewaySession
{
    public const string ClientId = "orbita-dev";

    private readonly HttpClient _http;
    private readonly CaptureHandler _capture;
    private readonly string _baseUrl;
    private readonly string _token;
    private readonly AnthropicClient _sdk;

    private GatewaySession(HttpClient http, CaptureHandler capture, string baseUrl, string token)
    {
        _http = http;
        _capture = capture;
        _baseUrl = baseUrl.TrimEnd('/');
        _token = token;
        // MaxRetries = 0: cada repetição do SDK seria um segundo Pedido (outra Reserva, outro gasto) e o MVA não tem idempotência.
        _sdk = new AnthropicClient { HttpClient = http, BaseUrl = _baseUrl, ApiKey = null, AuthToken = token, MaxRetries = 0 };
    }

    public static async Task<GatewaySession> OpenAsync(HttpClient http, CaptureHandler capture, string baseUrl, string? token, DevUser user, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(token)) return new GatewaySession(http, capture, baseUrl, token);

        try
        {
            using var r = await http.PostAsJsonAsync(new Uri(baseUrl.TrimEnd('/') + "/dev/token"), new { sub = user.Sub, tenant_id = user.Tenant, client_id = ClientId }, ct);
            if (!r.IsSuccessStatusCode)
                throw new ConnectionException($"O Gateway recusou o token de teste (HTTP {(int)r.StatusCode}). O /dev/token só existe em Development; fora dele, defina ORBITA_TOKEN.");
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
            var accessToken = doc.RootElement.GetProperty("access_token").GetString();
            if (string.IsNullOrWhiteSpace(accessToken)) throw new ConnectionException("O Gateway devolveu um token de teste vazio.");
            return new GatewaySession(http, capture, baseUrl, accessToken);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw Unreachable(baseUrl, e);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new ConnectionException("O Gateway respondeu ao /dev/token em um formato inesperado.");
        }
    }

    private static ConnectionException Unreachable(string baseUrl, Exception e) =>
        e is TaskCanceledException
            ? new ConnectionException($"O Gateway em {baseUrl} não respondeu a tempo (ajuste ORBITA_TIMEOUT_SECONDS).")
            : new ConnectionException($"Não alcancei o Gateway em {baseUrl}. Ele está no ar? (ORBITA_GATEWAY_URL)");

    public async Task<string> SendAsync(AgentDefinition agent, string prompt, CancellationToken ct)
    {
        var request = new MessageCreateParams
        {
            Model = agent.Model,
            MaxTokens = agent.MaxTokens,
            System = agent.Instructions,
            Messages = [new UserMessageParam { Content = prompt }],
        };

        try
        {
            var message = await _sdk.Messages.Create(request, ct);
            return string.Concat(message.Content.Select(b => b.Value as TextBlock).Where(b => b is not null).Select(b => b!.Text));
        }
        catch (AnthropicServiceException ex)
        {
            throw Refused(ex, _capture);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or AnthropicIOException)
        {
            throw Unreachable(_baseUrl, e);
        }
    }

    /// <summary>`GET /v1/usage`: o JSON do Gateway, sem recalcular nada.</summary>
    public async Task<string> GetUsageJsonAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _baseUrl + "/v1/usage");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            using var r = await _http.SendAsync(req, ct);
            var body = await r.Content.ReadAsStringAsync(ct);
            if (!r.IsSuccessStatusCode) throw RefusedFromBody((int)r.StatusCode, body, CaptureHandler.RetryAfterOf(r));
            return body;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw Unreachable(_baseUrl, e);
        }
    }

    private static GatewayRefusedException Refused(AnthropicServiceException ex, CaptureHandler capture) =>
        RefusedFromBody(capture.LastStatus, ex.Body.ToString(), capture.LastRetryAfter);

    private static GatewayRefusedException RefusedFromBody(int status, string? body, string? retryAfter)
    {
        string? code = null, requestId = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(body))
            {
                using var doc = JsonDocument.Parse(body);
                code = doc.RootElement.GetProperty("error").GetProperty("code").GetString();
                requestId = doc.RootElement.TryGetProperty("request_id", out var id) ? id.GetString() : null;
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { /* corpo sem o formato do Gateway */ }
        return new GatewayRefusedException(code ?? "sem_codigo", requestId, status, retryAfter);
    }
}
