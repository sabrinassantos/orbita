using System.Net.Http.Json;
using System.Text.Json;

namespace Orbita.Dev.Cli;

/// <summary>Pede ao Gateway o token de teste (`POST /dev/token`), que só existe em Development.</summary>
public static class DevTokenClient
{
    public static async Task<string> RequestAsync(HttpClient http, string baseUrl, DevUser user, CancellationToken ct)
    {
        try
        {
            using var r = await http.PostAsJsonAsync(new Uri(baseUrl.TrimEnd('/') + "/dev/token"), new { sub = user.Sub, tenant_id = user.Tenant, client_id = GatewaySession.ClientId }, ct);
            if (!r.IsSuccessStatusCode)
                throw new ConnectionException($"O Gateway recusou o token de teste (HTTP {(int)r.StatusCode}). O /dev/token só existe em Development; fora dele, defina ORBITA_TOKEN.");
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
            var accessToken = doc.RootElement.GetProperty("access_token").GetString();
            if (string.IsNullOrWhiteSpace(accessToken)) throw new ConnectionException("O Gateway devolveu um token de teste vazio.");
            return accessToken;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw ConnectionException.Unreachable(baseUrl, e);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new ConnectionException("O Gateway respondeu ao /dev/token em um formato inesperado.");
        }
    }
}
