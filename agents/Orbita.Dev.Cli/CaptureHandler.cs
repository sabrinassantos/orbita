namespace Orbita.Dev.Cli;

/// <summary>
/// Guarda o status e o `retry-after` da última resposta: o SDK não expõe cabeçalhos nas exceções, e a mensagem de
/// `429` precisa dizer quanto esperar. Um objeto por execução da CLI, sem estado compartilhado.
/// </summary>
public sealed class CaptureHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public int LastStatus { get; private set; }
    public string? LastRetryAfter { get; private set; }

    public static string? RetryAfterOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("retry-after", out var values) ? values.FirstOrDefault() : null;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        LastStatus = (int)response.StatusCode;
        LastRetryAfter = RetryAfterOf(response);
        return response;
    }
}
