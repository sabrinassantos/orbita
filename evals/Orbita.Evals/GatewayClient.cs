using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace Orbita.Evals;

public sealed record GatewayAnswer(string Text, long InputTokens, long OutputTokens, string? StopReason = null);

/// <summary>O Gateway recusou por orçamento: a rodada para (Teto da equipe `Evals` esgotado).</summary>
public sealed class BudgetExceededException(string message) : Exception(message);

/// <summary>Falha de um pedido que não é de orçamento (a execução vale nota 1 e a rodada segue).</summary>
public sealed class CallFailedException(string message) : Exception(message);

/// <summary>Fala com o Gateway só por HTTP e pelo SDK oficial: sem referência a Core, Api ou Data.</summary>
public sealed class GatewayClient(
    HttpClient http, string baseUrl, Func<TimeSpan, CancellationToken, Task>? delay = null, string? tenant = null, string? userSub = null)
{
    /// <summary>O Gateway limita pedidos por Usuário (30 por minuto por padrão): em <c>rate_limited</c> o runner espera e repete.</summary>
    public const int MaxRateLimitRetries = 4;
    public static readonly TimeSpan RateLimitWait = TimeSpan.FromSeconds(20);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public const string UserSub = "e0000000-0000-4000-8000-000000000003";
    public const string Tenant = "vertice";
    public const string ClientId = "orbita-evals";

    // O Tenant e o Usuário `Evals` do seed são o padrão; os testes trocam por um Tenant temporário para não gastar o Teto do banco compartilhado.
    private readonly string _tenant = string.IsNullOrWhiteSpace(tenant) ? Tenant : tenant;
    private readonly string _userSub = string.IsNullOrWhiteSpace(userSub) ? UserSub : userSub;

    private AnthropicClient? _sdk;
    private string? _token;

    private string Url(string path) => baseUrl.TrimEnd('/') + path;

    public async Task WaitReadyAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                using var r = await http.GetAsync(Url("/health/ready"), ct);
                if (r.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { /* o Gateway ainda está subindo */ }

            if (DateTime.UtcNow >= deadline) throw new EvalConfigException($"O Gateway em {baseUrl} não ficou pronto em {timeout.TotalSeconds:0} s.");
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    public async Task AuthenticateAsync(CancellationToken ct = default)
    {
        using var r = await http.PostAsJsonAsync(Url("/dev/token"), new { sub = _userSub, tenant_id = _tenant, client_id = ClientId }, ct);
        if (!r.IsSuccessStatusCode)
            throw new EvalConfigException($"Token de teste recusado pelo Gateway (HTTP {(int)r.StatusCode}). O /dev/token só existe em Development.");
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        _token = doc.RootElement.GetProperty("access_token").GetString();
        _sdk = new AnthropicClient { HttpClient = http, BaseUrl = baseUrl, AuthToken = _token, MaxRetries = 0 };
    }

    /// <summary>Aliases que o Usuário `Evals` enxerga em <c>/v1/models</c>.</summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Get, "/v1/models");
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("data").EnumerateArray().Select(m => m.GetProperty("id").GetString()!).ToList();
    }

    /// <summary>Gasto do mês da equipe `Evals`, do <c>/v1/usage</c>.</summary>
    public async Task<decimal> TeamSpentUsdAsync(CancellationToken ct = default)
    {
        using var req = Authorized(HttpMethod.Get, "/v1/usage");
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("team_cap").GetProperty("spent_usd").GetDecimal();
    }

    public async Task<GatewayAnswer> SendAsync(string alias, string? system, string prompt, int maxTokens, CancellationToken ct = default)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                return await SendOnceAsync(alias, system, prompt, maxTokens, ct);
            }
            catch (AnthropicRateLimitException ex) when (CodeOf(ex) == "rate_limited" && attempt < MaxRateLimitRetries)
            {
                attempt++;
                await _delay(RateLimitWait, ct);
            }
            catch (AnthropicRateLimitException ex) when (CodeOf(ex) == "budget_exceeded")
            {
                throw new BudgetExceededException("O Gateway respondeu 429 budget_exceeded: o Teto da equipe `Evals` (ou a Cota do Usuário) acabou.");
            }
            catch (AnthropicServiceException ex)
            {
                // Só o tipo e o código estável: nunca o corpo, que pode ecoar conteúdo.
                throw new CallFailedException($"{ex.GetType().Name} {CodeOf(ex) ?? "sem_codigo"}");
            }
        }
    }

    private async Task<GatewayAnswer> SendOnceAsync(string alias, string? system, string prompt, int maxTokens, CancellationToken ct)
    {
        if (_sdk is null) throw new InvalidOperationException("Chame AuthenticateAsync antes.");
        var request = new MessageCreateParams
        {
            Model = alias,
            MaxTokens = maxTokens,
            Messages = [new UserMessageParam { Content = prompt }],
        };
        if (!string.IsNullOrWhiteSpace(system)) request = request with { System = system };
        var message = await _sdk.Messages.Create(request, ct);

        var text = string.Concat(message.Content.Select(b => b.Value as TextBlock).Where(b => b is not null).Select(b => b!.Text));
        return new GatewayAnswer(text, message.Usage.InputTokens, message.Usage.OutputTokens, message.StopReason?.Raw());
    }

    private HttpRequestMessage Authorized(HttpMethod method, string path)
    {
        var req = new HttpRequestMessage(method, Url(path));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token ?? throw new InvalidOperationException("Chame AuthenticateAsync antes."));
        return req;
    }

    private static string? CodeOf(AnthropicServiceException ex)
    {
        try
        {
            var raw = ex.Body.ToString();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.GetProperty("error").GetProperty("code").GetString();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}
