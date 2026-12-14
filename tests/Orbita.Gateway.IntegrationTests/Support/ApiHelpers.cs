using System.Net.Http.Json;
using System.Text.Json;

namespace Orbita.Gateway.IntegrationTests.Support;

public sealed record ApiResult(HttpResponseMessage Response, JsonElement Body, string Raw)
{
    public int Status => (int)Response.StatusCode;
    public string? ErrorCode => Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty("error", out var e) && e.TryGetProperty("code", out var c) ? c.GetString() : null;
    public string? RequestId => Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty("request_id", out var r) ? r.GetString() : null;
    public string? Header(string name) => Response.Headers.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;
}

public static class ApiHelpers
{
    public static object Message(string model = "orbita-economico", string text = "Olá, mundo", int maxTokens = 256, bool? stream = null) =>
        stream is null
            ? new { model, max_tokens = maxTokens, messages = new[] { new { role = "user", content = text } } }
            : new { model, max_tokens = maxTokens, stream, messages = new[] { new { role = "user", content = text } } };

    public static async Task<ApiResult> PostMessages(this HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/v1/messages", body);
        return await Read(response);
    }

    public static async Task<ApiResult> GetUsage(this HttpClient client) => await Read(await client.GetAsync("/v1/usage"));

    public static async Task<ApiResult> GetModels(this HttpClient client) => await Read(await client.GetAsync("/v1/models"));

    public static async Task<ApiResult> Read(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        JsonElement body = default;
        if (raw.Length > 0 && raw.TrimStart().StartsWith('{')) body = JsonDocument.Parse(raw).RootElement.Clone();
        return new ApiResult(response, body, raw);
    }

    public static string[] ModelIds(this ApiResult r) =>
        r.Body.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("id").GetString()!).ToArray();
}

public static class RoutingHelpers
{
    private static readonly object[] OneTool = [new { name = "buscar_ata", description = "Busca uma ata", input_schema = new { type = "object" } }];

    /// <summary>Pedido com texto de <paramref name="chars"/> caracteres e, opcionalmente, uma definição de <c>tools</c>.</summary>
    public static object Request(string model, int chars = 20, bool tools = false) =>
        tools
            ? new { model, max_tokens = 256, messages = new[] { new { role = "user", content = new string('a', chars) } }, tools = OneTool }
            : new { model, max_tokens = 256, messages = new[] { new { role = "user", content = (object)new string('a', chars) } }, tools = (object[]?)null };

    public static string? RouteAlias(this ApiResult r) => r.Header("x-orbita-route-alias");
    public static string? RouteReason(this ApiResult r) => r.Header("x-orbita-route-reason");
}
