namespace Orbita.Gateway.Core.Errors;

/// <summary>
/// Erro canônico do núcleo: só status e código estável. O núcleo nunca monta o JSON de nenhum formato;
/// a borda de cada formato de entrada converte. Testes e auditoria dependem do código, nunca da mensagem.
/// </summary>
public sealed record CanonicalError(int Status, string Code, string Message)
{
    public static CanonicalError Unauthenticated(string message = "Credenciais ausentes ou inválidas.") => new(401, "unauthenticated", message);
    public static CanonicalError UserNotProvisioned() => new(403, "user_not_provisioned", "Usuário não provisionado neste tenant.");
    public static CanonicalError InvalidRequest(string message) => new(400, "invalid_request", message);
    public static CanonicalError UnknownModel(string alias) => new(400, "unknown_model", $"Alias de modelo desconhecido: '{alias}'.");
    public static CanonicalError StreamingNotSupported() => new(400, "streaming_not_supported", "Streaming não é suportado nesta versão.");
    public static CanonicalError UnsupportedContent() => new(400, "unsupported_content", "Só blocos de texto são suportados.");
    public static CanonicalError ContextTooLarge(int estimated, int max) => new(400, "context_too_large", $"O prompt estimado ({estimated} tokens) passa do limite de entrada do modelo ({max}).");
    public static CanonicalError AliasNotAllowed(string alias) => new(403, "alias_not_allowed", $"O Plano do usuário não permite o alias '{alias}'.");
    public static CanonicalError ProviderError() => new(502, "provider_error", "Erro no provedor do modelo.");
    public static CanonicalError ProviderTimeout() => new(504, "provider_timeout", "O provedor do modelo não respondeu a tempo.");
    public static CanonicalError ServiceUnavailable() => new(503, "service_unavailable", "Serviço indisponível.");
}

/// <summary>Lançada pelos adaptadores de provedor para devolver um erro já no vocabulário canônico.</summary>
public sealed class CanonicalErrorException(CanonicalError error) : Exception(error.Message)
{
    public CanonicalError Error { get; } = error;
}
