namespace Orbita.Providers.Anthropic;

/// <summary>Converte o <c>429</c> do Provedor em <see cref="ProviderRateLimitedException"/>, com o <c>retry-after</c> já lido.</summary>
internal sealed class RateLimitHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if ((int)response.StatusCode != 429) return response;

        var seconds = ParseRetryAfter(response);
        response.Dispose();
        throw new ProviderRateLimitedException(seconds);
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
