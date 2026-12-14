using System.Text.Json;
using Anthropic.Exceptions;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Lê o erro do Gateway a partir da exceção do SDK, sempre pelo código estável (nunca pelo texto).</summary>
public static class SdkErrors
{
    public static string? CodeOf(AnthropicServiceException ex) =>
        ReadFromBody(ex, body => body.GetProperty("error").GetProperty("code").GetString());

    public static string? RequestIdOf(AnthropicServiceException ex) =>
        ReadFromBody(ex, body => body.GetProperty("request_id").GetString());

    private static string? ReadFromBody(AnthropicServiceException ex, Func<JsonElement, string?> pick)
    {
        var raw = ex.Body.ToString();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        using var doc = JsonDocument.Parse(raw);
        return pick(doc.RootElement);
    }
}
