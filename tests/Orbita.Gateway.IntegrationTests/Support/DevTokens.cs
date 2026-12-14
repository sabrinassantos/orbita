using System.Net.Http.Json;
using System.Text.Json;

namespace Orbita.Gateway.IntegrationTests.Support;

public static class DevTokens
{
    /// <summary>Token pedido ao <c>/dev/token</c> do Gateway de teste, como uma Aplicação cliente (<paramref name="clientId"/> vira o <c>azp</c>).</summary>
    public static async Task<string> DevTokenAsync(this GatewayFactory f, string sub, string tenant, string clientId)
    {
        using var http = f.CreateClient();
        using var r = await http.PostAsJsonAsync("/dev/token", new { sub, tenant_id = tenant, client_id = clientId });
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("access_token").GetString()!;
    }
}
