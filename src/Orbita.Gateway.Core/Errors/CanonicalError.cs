namespace Orbita.Gateway.Core.Errors;

/// <summary>
/// Erro canônico do núcleo: só status e código estável. O núcleo nunca monta o JSON de nenhum formato;
/// a borda de cada formato de entrada converte. Testes e auditoria dependem do código, nunca da mensagem.
/// </summary>
/// <param name="RetryAfterSeconds">Espera sugerida ao cliente (header <c>retry-after</c>) ou, em erro do Provedor, a espera pedida por ele.</param>
/// <param name="Retryable">Só erro do Provedor: falha transitória (conexão, 429, 5xx) que a resiliência pode repetir uma vez.</param>
/// <param name="Limit">Só <c>budget_exceeded</c>: qual limite barrou (<c>quota</c> ou <c>team_cap</c>).</param>
public sealed record CanonicalError(int Status, string Code, string Message, int? RetryAfterSeconds = null, bool Retryable = false, string? Limit = null)
{
    public static CanonicalError Unauthenticated(string message = "Credenciais ausentes ou inválidas.") => new(401, "unauthenticated", message);
    public static CanonicalError UserNotProvisioned() => new(403, "user_not_provisioned", "Usuário não provisionado neste tenant.");
    public static CanonicalError InvalidRequest(string message) => new(400, "invalid_request", message);
    public static CanonicalError UnknownModel(string alias) => new(400, "unknown_model", $"Alias de modelo desconhecido: '{alias}'.");
    public static CanonicalError StreamingNotSupported() => new(400, "streaming_not_supported", "Streaming não é suportado nesta versão.");
    public static CanonicalError UnsupportedContent() => new(400, "unsupported_content", "Só blocos de texto são suportados.");
    public static CanonicalError ContextTooLarge(int estimated, int max) => new(400, "context_too_large", $"O prompt estimado ({estimated} tokens) passa do limite de entrada do modelo ({max}).");
    public static CanonicalError AliasNotAllowed(string alias) => new(403, "alias_not_allowed", $"O Plano do usuário não permite o alias '{alias}'.");
    public static CanonicalError ProviderError(bool retryable = false) => new(502, "provider_error", "Erro no provedor do modelo.", Retryable: retryable);
    public static CanonicalError ProviderRateLimited(int? retryAfterSeconds = null) =>
        new(429, "provider_rate_limited", "O provedor do modelo limitou a vazão. Tente novamente em instantes.", retryAfterSeconds, Retryable: true);
    public static CanonicalError BudgetExceeded(Budget.BudgetLimit limit) =>
        new(429, "budget_exceeded",
            limit == Budget.BudgetLimit.Quota ? "A Cota mensal do usuário foi esgotada." : "O Teto mensal da equipe foi esgotado.",
            Limit: Budget.BudgetLimitNames.Of(limit));
    public static CanonicalError RateLimited(int retryAfterSeconds) =>
        new(429, "rate_limited", "Muitos pedidos em pouco tempo. Aguarde e tente novamente.", retryAfterSeconds);
    public static CanonicalError ConcurrencyLimitExceeded() =>
        new(429, "concurrency_limit_exceeded", "Há pedidos demais em andamento para este usuário.");
    public static CanonicalError ProviderTimeout() => new(504, "provider_timeout", "O provedor do modelo não respondeu a tempo.");
    public static CanonicalError ServiceUnavailable() => new(503, "service_unavailable", "Serviço indisponível.");
}

/// <summary>Lançada pelos adaptadores de provedor para devolver um erro já no vocabulário canônico.</summary>
public sealed class CanonicalErrorException(CanonicalError error) : Exception(error.Message)
{
    public CanonicalError Error { get; } = error;
}
