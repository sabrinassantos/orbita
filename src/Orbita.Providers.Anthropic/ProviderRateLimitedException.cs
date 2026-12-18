namespace Orbita.Providers.Anthropic;

/// <summary>
/// O Provedor respondeu <c>429</c>. Leva o <c>retry-after</c> (que o SDK não expõe na exceção dele) junto com o erro,
/// sem canal global entre o handler HTTP e o cliente. Herda de <see cref="HttpRequestException"/> para que um SDK que embrulhe
/// falhas de rede continue tratando-a como falha de conexão, e o mapeamento procura esta exceção na cadeia.
/// </summary>
internal sealed class ProviderRateLimitedException(int? retryAfterSeconds) : HttpRequestException("O Provedor respondeu 429.")
{
    public int? RetryAfterSeconds { get; } = retryAfterSeconds;
}
